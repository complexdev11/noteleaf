using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using Microsoft.Win32;

// Messages between Noteleaf and its Chrome extension. Each is a length and then JSON, the form Chrome itself uses.
// Chrome starts this program a second time as a helper. The helper passes messages through a pipe that only this Windows user can open.
internal static class ChatFrames
{
    private const int Largest = 64 * 1024 * 1024;

    internal static byte[] Read(Stream stream)
    {
        var head = new byte[4];
        if (!Fill(stream, head)) return null;
        int length = BitConverter.ToInt32(head, 0);
        if (length < 2 || length > Largest) throw new InvalidDataException("A message from Chrome had a wrong size.");
        var body = new byte[length];
        return Fill(stream, body) ? body : null;
    }

    private static bool Fill(Stream stream, byte[] buffer)
    {
        for (int at = 0; at < buffer.Length; )
        {
            int count = stream.Read(buffer, at, buffer.Length - at);
            if (count == 0) return false;
            at += count;
        }
        return true;
    }

    internal static void Write(Stream stream, byte[] body)
    {
        var frame = new byte[body.Length + 4];
        BitConverter.GetBytes(body.Length).CopyTo(frame, 0);
        body.CopyTo(frame, 4);
        lock (stream) { stream.Write(frame, 0, frame.Length); stream.Flush(); }
    }

    private static JavaScriptSerializer Json { get { return new JavaScriptSerializer { MaxJsonLength = Largest }; } }
    internal static byte[] Encode(object message) { return Encoding.UTF8.GetBytes(Json.Serialize(message)); }
    internal static Dictionary<string, object> Decode(byte[] body) { return Json.Deserialize<Dictionary<string, object>>(Encoding.UTF8.GetString(body)); }

    internal static string Text(Dictionary<string, object> message, string name)
    {
        object value;
        return message.TryGetValue(name, out value) ? value as string : null;
    }

    internal static bool Flag(Dictionary<string, object> message, string name)
    {
        object value;
        return message.TryGetValue(name, out value) && value is bool && (bool)value;
    }
}

// The helper that Chrome starts. It lives as long as Chrome keeps the link open, also while Noteleaf is closed.
internal static class ChatHelper
{
    internal static void Run(string pipeName)
    {
        var fromChrome = Console.OpenStandardInput();
        var toChrome = Console.OpenStandardOutput();
        NamedPipeClientStream link = null;
        var reader = new Thread(() =>
        {
            try
            {
                for (byte[] body = ChatFrames.Read(fromChrome); body != null; body = ChatFrames.Read(fromChrome))
                {
                    var target = Volatile.Read(ref link);
                    if (target == null) continue;
                    try { ChatFrames.Write(target, body); }
                    catch (IOException) { }
                    catch (ObjectDisposedException) { }
                    catch (InvalidOperationException) { }
                }
            }
            catch (Exception) { }
            Environment.Exit(0);
        }) { IsBackground = true };
        reader.Start();
        try
        {
            ChatFrames.Write(toChrome, ChatFrames.Encode(new { type = "app", open = false }));
            while (true)
            {
                using (var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous))
                {
                    try { pipe.Connect(400); }
                    catch (TimeoutException) { Thread.Sleep(1200); continue; }
                    catch (IOException) { Thread.Sleep(1200); continue; }
                    Volatile.Write(ref link, pipe);
                    ChatFrames.Write(toChrome, ChatFrames.Encode(new { type = "app", open = true }));
                    try { for (byte[] body = ChatFrames.Read(pipe); body != null; body = ChatFrames.Read(pipe)) ChatFrames.Write(toChrome, body); }
                    catch (IOException) { }
                    Volatile.Write(ref link, null);
                }
                ChatFrames.Write(toChrome, ChatFrames.Encode(new { type = "app", open = false }));
            }
        }
        catch (IOException) { }
    }
}

internal sealed class ChatServer : IDisposable
{
    private sealed class Peer { internal NamedPipeServerStream Pipe; internal bool Ready, ChatGpt, Claude; internal string Version; }

    private readonly string name;
    private readonly List<Peer> peers = new List<Peer>();
    private readonly ManualResetEvent stop = new ManualResetEvent(false);
    // Both are raised on background threads.
    internal event Action Changed;
    internal event Action<Dictionary<string, object>> Received;

    internal ChatServer(string pipeName)
    {
        name = pipeName;
        new Thread(Listen) { IsBackground = true, Name = "Noteleaf Chrome link" }.Start();
    }

    internal static string DefaultName { get { return "Noteleaf.Chrome." + WindowsIdentity.GetCurrent().User.Value; } }
    internal bool Connected { get { lock (peers) return peers.Any(peer => peer.Ready); } }
    internal string Version { get { lock (peers) return peers.Where(peer => peer.Ready).Select(peer => peer.Version).LastOrDefault(); } }
    internal bool TabOn(string site) { lock (peers) return peers.Any(peer => On(peer, site)); }
    private static bool On(Peer peer, string site) { return peer.Ready && (site == "claude" ? peer.Claude : peer.ChatGpt); }

    // Prefers the Chrome profile that has a chat of this site open.
    internal void Send(string site, IEnumerable<object> messages)
    {
        Peer target;
        lock (peers) target = peers.LastOrDefault(peer => On(peer, site)) ?? peers.LastOrDefault(peer => peer.Ready);
        if (target == null) throw new IOException("Chrome is not linked.");
        foreach (var message in messages) ChatFrames.Write(target.Pipe, ChatFrames.Encode(message));
    }

    // For answers to a screenshot. Each Chrome profile knows its own.
    internal void SendAll(object message)
    {
        Peer[] targets;
        lock (peers) targets = peers.Where(peer => peer.Ready).ToArray();
        byte[] body = ChatFrames.Encode(message);
        foreach (var peer in targets)
            try { ChatFrames.Write(peer.Pipe, body); }
            catch (IOException) { }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
    }

    private void Listen()
    {
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User, PipeAccessRights.FullControl, AccessControlType.Allow));
        while (!stop.WaitOne(0))
        {
            NamedPipeServerStream pipe = null;
            try
            {
                pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 8, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 65536, 65536, security);
                var waiting = pipe.BeginWaitForConnection(null, null);
                if (WaitHandle.WaitAny(new[] { waiting.AsyncWaitHandle, stop }) == 1) { pipe.Dispose(); return; }
                pipe.EndWaitForConnection(waiting);
            }
            catch (IOException) { if (pipe != null) pipe.Dispose(); stop.WaitOne(1000); continue; }
            catch (UnauthorizedAccessException) { stop.WaitOne(5000); continue; }
            var peer = new Peer { Pipe = pipe };
            lock (peers) peers.Add(peer);
            new Thread(() => Follow(peer)) { IsBackground = true, Name = "Noteleaf Chrome messages" }.Start();
        }
    }

    private void Follow(Peer peer)
    {
        try
        {
            for (byte[] body = ChatFrames.Read(peer.Pipe); body != null; body = ChatFrames.Read(peer.Pipe))
            {
                var message = ChatFrames.Decode(body);
                if (message == null) continue;
                if (ChatFrames.Text(message, "type") == "state")
                {
                    lock (peers)
                    {
                        peer.Ready = true;
                        peer.Version = ChatFrames.Text(message, "version");
                        peer.ChatGpt = ChatFrames.Flag(message, "chatgpt");
                        peer.Claude = ChatFrames.Flag(message, "claude");
                    }
                    Raise();
                }
                else if (Received != null) Received(message);
            }
        }
        catch (IOException) { }
        catch (ObjectDisposedException) { }
        catch (InvalidOperationException) { }
        catch (ArgumentException) { }
        lock (peers) peers.Remove(peer);
        peer.Pipe.Dispose();
        Raise();
    }

    private void Raise() { var handler = Changed; if (handler != null && !stop.WaitOne(0)) handler(); }

    public void Dispose()
    {
        stop.Set();
        lock (peers) foreach (var peer in peers) peer.Pipe.Dispose();
    }
}

internal static class ChatSetup
{
    internal const string ExtensionId = "hihickjefglihnccmfbljoaenclhdjaa";
    private const string HostName = "com.noteleaf.link";
    private const string RegistryPath = @"Software\Google\Chrome\NativeMessagingHosts\" + HostName;
    internal static readonly string[] Files = { "manifest.json", "worker.js", "page.js", "popup.html", "popup.js", "shot.js", "shot.html", "icon.png" };

    private static string version;
    internal static string ExtensionVersion
    {
        get
        {
            if (version != null) return version;
            using (var source = Assembly.GetExecutingAssembly().GetManifestResourceStream("Extension.manifest.json"))
            using (var copy = new MemoryStream())
            {
                source.CopyTo(copy);
                return version = ChatFrames.Text(ChatFrames.Decode(copy.ToArray()), "version");
            }
        }
    }

    internal static string ExtensionFolder(string home) { return Path.Combine(home, "Chrome extension"); }

    internal static void WriteExtension(string home)
    {
        string folder = ExtensionFolder(home);
        Directory.CreateDirectory(folder);
        foreach (string file in Files)
            using (var source = Assembly.GetExecutingAssembly().GetManifestResourceStream("Extension." + file))
            using (var target = File.Create(Path.Combine(folder, file))) source.CopyTo(target);
    }

    // Chrome reads this file to learn which program to start and which extension may ask for it.
    internal static string WriteHost(string home)
    {
        string file = Path.Combine(home, "chrome-link.json");
        File.WriteAllBytes(file, ChatFrames.Encode(new { name = HostName, description = "Noteleaf", path = Assembly.GetExecutingAssembly().Location,
            type = "stdio", allowed_origins = new[] { "chrome-extension://" + ExtensionId + "/" } }));
        return file;
    }

    internal static void Register(string home)
    {
        WriteExtension(home);
        using (var key = Registry.CurrentUser.CreateSubKey(RegistryPath)) key.SetValue("", WriteHost(home));
    }

    internal static void Unregister() { Registry.CurrentUser.DeleteSubKey(RegistryPath, false); }

    internal static bool ChromeRunning()
    {
        var found = Process.GetProcessesByName("chrome");
        foreach (var process in found) process.Dispose();
        return found.Length > 0;
    }

    internal static string ChromePath()
    {
        foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
            using (var key = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\App Paths\chrome.exe"))
            {
                string path = key == null ? null : key.GetValue("") as string;
                if (path != null && File.Exists(path)) return path;
            }
        return null;
    }

    internal static string SiteOf(string link) { return link != null && link.StartsWith("https://claude.ai/", StringComparison.Ordinal) ? "claude" : "chatgpt"; }
    internal static string SiteName(string site) { return site == "claude" ? "Claude" : "ChatGPT"; }

    // Returns the clean address, an empty string for no link, or null with a reason.
    internal static string CleanLink(string text, bool claudeAllowed, out string problem)
    {
        problem = null;
        text = (text ?? "").Trim();
        if (text.Length == 0) return "";
        if (text.IndexOf("://", StringComparison.Ordinal) < 0) text = "https://" + text;
        Uri link;
        string host = Uri.TryCreate(text, UriKind.Absolute, out link) ? Regex.Replace(link.Host.ToLowerInvariant(), "^www\\.", "") : "";
        if (host == "chat.openai.com") host = "chatgpt.com";
        if (host == "claude.ai" && !claudeAllowed) problem = "Claude cannot return pictures. Use a ChatGPT chat here.";
        else if (link == null || link.Scheme != "https" || host != "chatgpt.com" && host != "claude.ai")
            problem = claudeAllowed ? "Paste the address of a ChatGPT or Claude chat." : "Paste the address of a ChatGPT chat.";
        else if (link.AbsolutePath.StartsWith("/share", StringComparison.Ordinal)) problem = "This is a shared copy. Open the chat itself and copy its address.";
        else if (link.AbsolutePath.Trim('/').Length == 0) problem = "This is the start page. Open the chat first, then copy its address.";
        return problem != null ? null : "https://" + host + link.AbsolutePath.TrimEnd('/');
    }
}
