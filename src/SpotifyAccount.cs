using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

// Spotify's official connection: the volume slider of the Spotify app on this PC, the queue and the song search (SpotifySongs.cs).
// The user signs in on Spotify's own page. Noteleaf never sees the password, and asks only to see and control playback devices.
// All requests run on one background thread.
internal sealed partial class SpotifyAccount : IDisposable
{
    internal const string Address = "http://127.0.0.1:8377/noteleaf";
    private const string Scope = "user-read-playback-state user-modify-playback-state";
    private static readonly byte[] Purpose = Encoding.ASCII.GetBytes("Noteleaf Spotify");

    private readonly string file, accounts, api, computer;
    private readonly AutoResetEvent wake = new AutoResetEvent(false);
    private readonly object gate = new object();
    private Thread worker;
    private string clientId, refresh, access;
    private DateTime accessEnds, holdUntil, waitUntil, nextLook;
    private double? wanted, level;
    private string device, status = "";
    private TcpListener waiting;
    private volatile bool stopped, watching;
    private int attempt;

    // Raised on a background thread when the level or the status changes.
    internal event Action Changed;
    internal Action<string> OpenPage = address => { using (Process.Start(new ProcessStartInfo(address) { UseShellExecute = true })) { } };

    internal SpotifyAccount(string folder, string accountsAddress = "https://accounts.spotify.com", string apiAddress = "https://api.spotify.com", string computerName = null)
    {
        file = Path.Combine(folder, "spotify.json");
        accounts = accountsAddress;
        api = apiAddress;
        computer = computerName ?? Environment.MachineName;
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        Load();
        status = SignedIn ? "Connecting…" : "Not connected";
        if (SignedIn) StartWorker();
    }

    internal bool SignedIn { get { lock (gate) return refresh != null; } }
    internal string ClientId { get { lock (gate) return clientId ?? ""; } }
    internal string Status { get { lock (gate) return status; } }
    // The volume of Spotify on this PC, or nothing while it cannot be reached.
    internal double? Level { get { lock (gate) return level; } }
    internal bool Watching { get { return watching; } set { if (watching == value) return; watching = value; if (value) wake.Set(); } }

    internal bool SetVolume(double volume)
    {
        lock (gate)
        {
            if (!level.HasValue) return false;
            wanted = level = volume;
            holdUntil = DateTime.UtcNow.AddSeconds(3);
        }
        wake.Set();
        return true;
    }

    public void Dispose() { stopped = true; CancelSignIn(); wake.Set(); }

    private void Say(string text, bool lost = false)
    {
        lock (gate)
        {
            bool same = status == text && (!lost || !level.HasValue);
            status = text;
            if (lost) { level = wanted = null; device = null; }
            if (same) return;
        }
        Raise();
    }

    private void Raise() { var handler = Changed; if (handler != null && !stopped) handler(); }

    // Saved for this Windows user only. The key is of no use on another PC or account.
    private void Load()
    {
        try
        {
            if (!File.Exists(file)) return;
            var saved = new JavaScriptSerializer().Deserialize<Dictionary<string, string>>(File.ReadAllText(file, Encoding.UTF8));
            string key;
            saved.TryGetValue("client", out clientId);
            if (saved.TryGetValue("key", out key) && key != null)
                refresh = Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(key), Purpose, DataProtectionScope.CurrentUser));
        }
        catch (Exception error)
        {
            if (!(error is IOException || error is UnauthorizedAccessException || error is CryptographicException || error is FormatException || error is ArgumentException || error is InvalidOperationException)) throw;
        }
    }

    private void Save()
    {
        var saved = new Dictionary<string, string>();
        lock (gate)
        {
            saved["client"] = clientId;
            if (refresh != null) saved["key"] = Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(refresh), Purpose, DataProtectionScope.CurrentUser));
        }
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllText(file + ".new", new JavaScriptSerializer().Serialize(saved), new UTF8Encoding(false));
            if (File.Exists(file)) File.Replace(file + ".new", file, null); else File.Move(file + ".new", file);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    internal static bool IsClientId(string text) { return text != null && text.Length == 32 && text.All(Uri.IsHexDigit); }

    private static string Web64(byte[] bytes) { return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_'); }

    private static string RandomText()
    {
        var bytes = new byte[48];
        using (var random = RandomNumberGenerator.Create()) random.GetBytes(bytes);
        return Web64(bytes);
    }

    // Opens Spotify's sign-in page and waits for the browser to come back to this PC.
    internal void SignIn(string client)
    {
        CancelSignIn();
        int mine = Interlocked.Increment(ref attempt);
        TcpListener listener;
        try { listener = new TcpListener(IPAddress.Loopback, 8377); listener.ExclusiveAddressUse = true; listener.Start(); }
        // Spotify accepts another port on this PC.
        catch (SocketException) { listener = new TcpListener(IPAddress.Loopback, 0); listener.Start(); }
        waiting = listener;
        string back = "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port + "/noteleaf", secret = RandomText(), state = RandomText(), challenge;
        using (var hash = SHA256.Create()) challenge = Web64(hash.ComputeHash(Encoding.ASCII.GetBytes(secret)));
        Say("Waiting for you in the browser…");
        new Thread(delegate() { Await(listener, mine, client, back, secret, state); }) { IsBackground = true, Name = "Noteleaf Spotify sign-in" }.Start();
        OpenPage(accounts + "/authorize?" + Form("client_id", client, "response_type", "code", "redirect_uri", back, "scope", Scope,
            "state", state, "code_challenge_method", "S256", "code_challenge", challenge));
    }

    internal void CancelSignIn()
    {
        Interlocked.Increment(ref attempt);
        var listener = waiting;
        waiting = null;
        if (listener != null) listener.Stop();
    }

    private void Await(TcpListener listener, int mine, string client, string back, string secret, string state)
    {
        var ends = DateTime.UtcNow.AddMinutes(10);
        try
        {
            while (true)
            {
                while (!listener.Pending())
                {
                    if (mine != attempt) return;
                    if (DateTime.UtcNow > ends) { Say(SignedIn ? "Connected" : "Sign-in timed out. Press Connect to try again."); return; }
                    Thread.Sleep(100);
                }
                using (var visitor = listener.AcceptTcpClient())
                {
                    visitor.ReceiveTimeout = visitor.SendTimeout = 3000;
                    try
                    {
                        var stream = visitor.GetStream();
                        var values = ReadRequest(stream);
                        string got, code;
                        // Anything that did not come from this sign-in is refused.
                        if (values == null || !values.TryGetValue("state", out got) || got != state) { Answer(stream, "404 Not Found", "Nothing here."); continue; }
                        if (!values.TryGetValue("code", out code))
                        {
                            Answer(stream, "200 OK", "Spotify was not connected. You can close this tab.");
                            Say(SignedIn ? "Connected" : "You did not allow it on Spotify's page.");
                            return;
                        }
                        string problem = Trade(client, Form("grant_type", "authorization_code", "code", code, "redirect_uri", back, "client_id", client, "code_verifier", secret));
                        Answer(stream, "200 OK", problem == null ? "Noteleaf is connected to Spotify. You can close this tab." : "Spotify was not connected. Noteleaf shows the reason.");
                        if (problem != null) Say(problem);
                        else { waitUntil = nextLook = DateTime.MinValue; StartWorker(); Say("Connecting…"); wake.Set(); }
                        return;
                    }
                    catch (IOException) { }
                }
            }
        }
        catch (SocketException) { }
        catch (InvalidOperationException) { }
        finally { listener.Stop(); }
    }

    private static Dictionary<string, string> ReadRequest(Stream stream)
    {
        var text = new StringBuilder();
        var buffer = new byte[4096];
        while (text.Length < 16000 && text.ToString().IndexOf("\r\n\r\n", StringComparison.Ordinal) < 0)
        {
            int count = stream.Read(buffer, 0, buffer.Length);
            if (count == 0) break;
            text.Append(Encoding.ASCII.GetString(buffer, 0, count));
        }
        var parts = text.ToString().Split(new[] { '\r' }, 2)[0].Split(' ');
        if (parts.Length < 2 || parts[0] != "GET" || !parts[1].StartsWith("/noteleaf?", StringComparison.Ordinal)) return null;
        var values = new Dictionary<string, string>();
        foreach (var pair in parts[1].Substring(10).Split('&'))
        {
            int equals = pair.IndexOf('=');
            if (equals > 0) values[pair.Substring(0, equals)] = Uri.UnescapeDataString(pair.Substring(equals + 1).Replace('+', ' '));
        }
        return values;
    }

    private static void Answer(Stream stream, string code, string message)
    {
        var body = Encoding.UTF8.GetBytes("<!doctype html><meta charset=utf-8><title>Noteleaf</title><body style=\"font:18px 'Segoe UI',sans-serif;margin:20vh auto;max-width:28em;text-align:center\">" + message);
        var head = Encoding.ASCII.GetBytes("HTTP/1.1 " + code + "\r\nContent-Type: text/html; charset=utf-8\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nConnection: close\r\nContent-Length: " + body.Length + "\r\n\r\n");
        stream.Write(head, 0, head.Length);
        stream.Write(body, 0, body.Length);
        stream.Flush();
    }

    internal void SignOut()
    {
        CancelSignIn();
        lock (gate) { refresh = access = null; }
        Save();
        Say("Not connected", true);
    }

    private static string Form(params string[] pairs)
    {
        var parts = new List<string>();
        for (int i = 0; i < pairs.Length; i += 2) parts.Add(pairs[i] + "=" + Uri.EscapeDataString(pairs[i + 1]));
        return string.Join("&", parts);
    }

    private sealed class Reply
    {
        internal int Code, Wait;
        internal string Text = "";
        internal Dictionary<string, object> Values()
        {
            try { return new JavaScriptSerializer().DeserializeObject(Text) as Dictionary<string, object> ?? new Dictionary<string, object>(); }
            catch (ArgumentException) { return new Dictionary<string, object>(); }
            catch (InvalidOperationException) { return new Dictionary<string, object>(); }
        }
    }

    // Code 0 means there was no answer at all.
    private static Reply Ask(string method, string address, string token, string form)
    {
        var request = (HttpWebRequest)WebRequest.Create(address);
        request.Method = method;
        request.Timeout = request.ReadWriteTimeout = 8000;
        request.AllowAutoRedirect = false;
        request.UserAgent = "Noteleaf";
        if (token != null) request.Headers[HttpRequestHeader.Authorization] = "Bearer " + token;
        HttpWebResponse response = null;
        try
        {
            if (method != "GET")
            {
                var bytes = Encoding.UTF8.GetBytes(form ?? "");
                if (form != null) request.ContentType = form.StartsWith("{", StringComparison.Ordinal) ? "application/json" : "application/x-www-form-urlencoded";
                request.ContentLength = bytes.Length;
                using (var stream = request.GetRequestStream()) stream.Write(bytes, 0, bytes.Length);
            }
            try { response = (HttpWebResponse)request.GetResponse(); }
            catch (WebException error) { response = error.Response as HttpWebResponse; if (response == null) return new Reply(); }
            var reply = new Reply { Code = (int)response.StatusCode };
            int.TryParse(response.Headers["Retry-After"], out reply.Wait);
            using (var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8)) reply.Text = reader.ReadToEnd();
            return reply;
        }
        catch (WebException) { return new Reply(); }
        catch (IOException) { return new Reply(); }
        finally { if (response != null) response.Close(); }
    }

    // Trades a code or the saved key for an hour of access. Returns what went wrong, or nothing.
    private string Trade(string client, string form)
    {
        var reply = Ask("POST", accounts + "/api/token", null, form);
        var values = reply.Values();
        object value;
        if (reply.Code == 200 && values.TryGetValue("access_token", out value) && value is string)
        {
            lock (gate)
            {
                access = (string)value;
                clientId = client;
                accessEnds = DateTime.UtcNow.AddSeconds((values.TryGetValue("expires_in", out value) ? Convert.ToInt32(value) : 3600) - 60);
                // The old key stops working when a new one comes.
                if (values.TryGetValue("refresh_token", out value) && value is string) refresh = (string)value;
            }
            Save();
            return null;
        }
        string error = values.TryGetValue("error", out value) ? value as string : null;
        if (error == "invalid_grant") return "Spotify ended the connection. Press Connect again.";
        if (error == "invalid_client") return "Spotify does not know this Client ID. Check it.";
        if (reply.Code == 0) return "Spotify could not be reached. Check the internet connection.";
        if (reply.Code == 429) Pause(Math.Max(reply.Wait, 30));
        return "Spotify did not accept the sign-in (" + reply.Code + ").";
    }

    private void Pause(int seconds) { waitUntil = DateTime.UtcNow.AddSeconds(Math.Min(seconds, 86400)); }

    private void StartWorker()
    {
        lock (gate)
        {
            if (worker != null) return;
            worker = new Thread(Run) { IsBackground = true, Name = "Noteleaf Spotify account", Priority = ThreadPriority.BelowNormal };
            worker.Start();
        }
    }

    private void Run()
    {
        while (!stopped)
        {
            Action job;
            if (jobs.TryDequeue(out job)) { job(); continue; }
            double? send;
            string target;
            lock (gate) { send = wanted; wanted = null; target = device; }
            var now = DateTime.UtcNow;
            if (!SignedIn || now < waitUntil && !send.HasValue || !send.HasValue && (!watching || now < nextLook))
            {
                bool idle = !SignedIn || !watching;
                wake.WaitOne(idle ? Timeout.Infinite : (int)Math.Max(50, Math.Min(5000, ((waitUntil > nextLook ? waitUntil : nextLook) - now).TotalMilliseconds)));
                continue;
            }
            if (!EnsureAccess()) continue;
            if (send.HasValue)
            {
                if (target != null) Handle(Request("PUT", "/v1/me/player/volume?volume_percent=" + (int)Math.Round(send.Value * 100) + "&device_id=" + Uri.EscapeDataString(target)));
                nextLook = DateTime.UtcNow.AddSeconds(3);
                // A long drag becomes a few requests a second. The last place always counts.
                Thread.Sleep(250);
            }
            else
            {
                nextLook = now.AddSeconds(5);
                var reply = Request("GET", "/v1/me/player/devices");
                if (Handle(reply)) ReadDevices(reply);
            }
        }
    }

    private bool EnsureAccess()
    {
        string client, key;
        lock (gate) { if (access != null && DateTime.UtcNow < accessEnds) return true; client = clientId; key = refresh; }
        if (key == null) return false;
        string problem = Trade(client, Form("grant_type", "refresh_token", "refresh_token", key, "client_id", client));
        if (problem == null) return true;
        // Another sign-in may have finished meanwhile.
        lock (gate) { if (refresh != key) return false; if (problem.StartsWith("Spotify ended", StringComparison.Ordinal)) refresh = access = null; }
        if (!SignedIn) Save(); else if (waitUntil < DateTime.UtcNow) Pause(30);
        Say(problem, true);
        return false;
    }

    private Reply Request(string method, string path, string body = null)
    {
        string token;
        lock (gate) token = access;
        var reply = Ask(method, api + path, token, body);
        if (reply.Code != 401) return reply;
        lock (gate) access = null;
        if (!EnsureAccess()) return new Reply { Code = -1 };
        lock (gate) token = access;
        return Ask(method, api + path, token, body);
    }

    private bool Handle(Reply reply)
    {
        if (reply.Code >= 200 && reply.Code < 300) return true;
        if (reply.Code == -1) return false;
        if (reply.Code == 404) { nextLook = DateTime.MinValue; return false; }
        if (reply.Code == 429) { Pause(Math.Max(reply.Wait, 5)); Say("Spotify asked Noteleaf to wait a little.", true); }
        else if (reply.Code == 403) { Pause(300); Say("Spotify refused. It needs Premium, and the app must belong to the same account.", true); }
        else if (reply.Code == 0) { Pause(30); Say("No connection to Spotify", true); }
        else { Pause(60); Say("Spotify answered with an error (" + reply.Code + ").", true); }
        return false;
    }

    private void ReadDevices(Reply reply)
    {
        object list;
        var here = new List<Dictionary<string, object>>();
        if (reply.Values().TryGetValue("devices", out list) && list is object[])
            foreach (var item in ((object[])list).OfType<Dictionary<string, object>>())
                if (Text(item, "type").Equals("Computer", StringComparison.OrdinalIgnoreCase) && !Text(item, "name").StartsWith("Web Player", StringComparison.OrdinalIgnoreCase) &&
                    Text(item, "id").Length > 0 && !Is(item, "is_restricted", false) && Is(item, "supports_volume", true)) here.Add(item);
        // A phone or another computer must never change with this slider.
        var mine = here.FirstOrDefault(item => Text(item, "name").Equals(computer, StringComparison.OrdinalIgnoreCase));
        object volume;
        if (mine == null || !mine.TryGetValue("volume_percent", out volume) || volume == null) { Say("Connected. Waiting for Spotify on this PC.", true); return; }
        bool changed;
        lock (gate)
        {
            device = Text(mine, "id");
            double now = Convert.ToDouble(volume) / 100;
            // Spotify can report the old level for a moment after a change.
            bool hold = level.HasValue && DateTime.UtcNow < holdUntil;
            changed = !hold && level != now || status != "Connected";
            if (!hold) level = now;
            status = "Connected";
        }
        if (changed) Raise();
    }

    private static string Text(Dictionary<string, object> item, string name) { object value; return item.TryGetValue(name, out value) ? value as string ?? "" : ""; }
    private static bool Is(Dictionary<string, object> item, string name, bool otherwise) { object value; return item.TryGetValue(name, out value) && value is bool ? (bool)value : otherwise; }
}
