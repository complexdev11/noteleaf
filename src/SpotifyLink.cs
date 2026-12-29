using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Media.Imaging;
using Windows.Foundation;
using Windows.Media;
using Windows.Media.Control;
using Windows.Storage.Streams;

// What the Spotify app on this PC is doing. A new object is made for each change.
internal sealed class SpotifyState
{
    internal bool Unsupported, Running, Connected, Playing, Shuffle, CanSkip, CanGoBack, CanShuffle, CanRepeat, HasVolume, Muted;
    internal string Title = "", Artist = "";
    internal int Repeat;
    internal double Volume;
    internal BitmapSource Art;

    internal bool Same(SpotifyState other)
    {
        return other != null && Unsupported == other.Unsupported && Running == other.Running && Connected == other.Connected && Playing == other.Playing &&
            Shuffle == other.Shuffle && CanSkip == other.CanSkip && CanGoBack == other.CanGoBack && CanShuffle == other.CanShuffle && CanRepeat == other.CanRepeat &&
            HasVolume == other.HasVolume && Muted == other.Muted && Title == other.Title && Artist == other.Artist && Repeat == other.Repeat &&
            Math.Abs(Volume - other.Volume) < .004 && Art == other.Art;
    }
}

// Talks to the Spotify app through Windows: its media controls, and the app's own volume in the Windows mixer.
// With the optional account connection the volume is the slider inside Spotify instead. Everything runs on one background thread, away from the pen.
internal sealed class SpotifyLink : IDisposable
{
    private readonly string app;
    private readonly ConcurrentQueue<string> commands = new ConcurrentQueue<string>();
    private readonly AutoResetEvent wake = new AutoResetEvent(false);
    private readonly object gate = new object();
    private readonly AppVolume sound;
    private readonly SpotifyAccount account;
    private double? wantedVolume;
    private bool lowered = true;
    private double loud = .5;
    private volatile bool stopped, watching;
    // Raised on the background thread.
    internal event Action<SpotifyState> Changed;

    internal SpotifyLink(string appName = "Spotify", SpotifyAccount connection = null)
    {
        app = appName;
        sound = new AppVolume(app);
        account = connection;
        if (account != null) account.Changed += Wake;
        new Thread(Run) { IsBackground = true, Name = "Noteleaf Spotify", Priority = ThreadPriority.BelowNormal }.Start();
    }

    // Nothing is asked while the controls are out of sight.
    internal bool Watching { get { return watching; } set { watching = value; if (value) wake.Set(); } }
    internal void Do(string command) { commands.Enqueue(command); wake.Set(); }
    internal void SetVolume(double volume) { lock (gate) wantedVolume = Math.Max(0, Math.Min(1, volume)); wake.Set(); }
    private void Wake() { wake.Set(); }
    public void Dispose()
    {
        stopped = true;
        if (account != null) { account.Changed -= Wake; account.Watching = false; }
        wake.Set();
    }

    private void Run()
    {
        SpotifyMedia media = null;
        SpotifyState shown = null;
        int soon = 0;
        while (!stopped)
        {
            wake.WaitOne(soon > 0 ? 200 : watching ? 1000 : Timeout.Infinite);
            if (stopped) return;
            if (soon > 0) soon--;
            SpotifyState state;
            try
            {
                if (media == null) media = new SpotifyMedia(app);
                string command;
                while (commands.TryDequeue(out command))
                {
                    if (command == "mute") ToggleMute();
                    else media.Do(command);
                    // Spotify needs a moment to report the change.
                    soon = 8;
                }
                double? volume;
                lock (gate) { volume = wantedVolume; wantedVolume = null; }
                if (volume.HasValue) { SetLevel(volume.Value); if (soon < 5) soon = 5; }
                state = media.Read();
                state.Running = state.Connected || IsRunning();
                if (state.Running) sound.Read(state); else sound.Forget();
                if (account != null) { account.Watching = watching && state.Running; ReadAccount(state); }
            }
            catch (TypeLoadException) { Report(new SpotifyState { Unsupported = true }); return; }
            catch (FileNotFoundException) { Report(new SpotifyState { Unsupported = true }); return; }
            catch (Exception)
            {
                // Spotify closed in the middle of a question. The next round starts over.
                media = null;
                sound.Forget();
                state = new SpotifyState { Running = IsRunning() };
            }
            if (state.Same(shown)) continue;
            shown = state;
            Report(state);
        }
    }

    // Spotify's own slider when the account reaches it. Otherwise the level in Windows.
    private void SetLevel(double volume)
    {
        if (account != null && account.SetVolume(volume)) { sound.Set(1); lowered = false; }
        else { sound.Set(volume); lowered = true; }
    }

    private void ReadAccount(SpotifyState state)
    {
        double? own = account.Level;
        if (!state.Running || !own.HasValue) return;
        double level = own.Value;
        // What Noteleaf turned down in Windows moves into Spotify's slider, equally loud.
        if (lowered && state.HasVolume)
        {
            lowered = false;
            if (state.Volume < .995 && account.SetVolume(level *= state.Volume)) sound.Raise();
        }
        if (level > .005) loud = level; else state.Muted = true;
        state.Volume = level;
        state.HasVolume = true;
    }

    private void ToggleMute()
    {
        if (account == null || !account.Level.HasValue) { sound.ToggleMute(); return; }
        var now = new SpotifyState();
        sound.Read(now);
        if (now.Muted) sound.ToggleMute();
        else SetLevel(account.Level.Value > .005 ? 0 : loud);
    }

    private void Report(SpotifyState state) { var handler = Changed; if (handler != null && !stopped) handler(state); }

    private bool IsRunning()
    {
        var found = Process.GetProcessesByName(app);
        foreach (var process in found) process.Dispose();
        return found.Length > 0;
    }
}

internal sealed class SpotifyMedia
{
    private readonly string app;
    private readonly GlobalSystemMediaTransportControlsSessionManager manager;
    private string artFor;
    private int artTries;
    private byte[] artBytes;
    private BitmapSource art;

    internal SpotifyMedia(string appName)
    {
        app = appName;
        manager = Wait(GlobalSystemMediaTransportControlsSessionManager.RequestAsync());
    }

    private static T Wait<T>(IAsyncOperation<T> work)
    {
        for (int i = 0; work.Status == AsyncStatus.Started; i++)
        {
            if (i > 600) throw new TimeoutException();
            Thread.Sleep(5);
        }
        return work.GetResults();
    }

    private GlobalSystemMediaTransportControlsSession Find()
    {
        return manager.GetSessions().FirstOrDefault(item => (item.SourceAppUserModelId ?? "").IndexOf(app, StringComparison.OrdinalIgnoreCase) >= 0);
    }

    internal void Do(string command)
    {
        var session = Find();
        if (session == null) return;
        var info = session.GetPlaybackInfo();
        if (command == "toggle") Wait(session.TryTogglePlayPauseAsync());
        else if (command == "next") Wait(session.TrySkipNextAsync());
        else if (command == "previous") Wait(session.TrySkipPreviousAsync());
        else if (command == "shuffle") Wait(session.TryChangeShuffleActiveAsync(info.IsShuffleActive != true));
        else if (command == "repeat")
            Wait(session.TryChangeAutoRepeatModeAsync(info.AutoRepeatMode == MediaPlaybackAutoRepeatMode.List ? MediaPlaybackAutoRepeatMode.Track :
                info.AutoRepeatMode == MediaPlaybackAutoRepeatMode.Track ? MediaPlaybackAutoRepeatMode.None : MediaPlaybackAutoRepeatMode.List));
    }

    internal SpotifyState Read()
    {
        var state = new SpotifyState();
        var session = Find();
        if (session == null) return state;
        var info = session.GetPlaybackInfo();
        var track = Wait(session.TryGetMediaPropertiesAsync());
        state.Connected = true;
        state.Playing = info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        state.CanSkip = info.Controls.IsNextEnabled;
        state.CanGoBack = info.Controls.IsPreviousEnabled;
        state.CanShuffle = info.Controls.IsShuffleEnabled;
        state.CanRepeat = info.Controls.IsRepeatEnabled;
        state.Shuffle = info.IsShuffleActive == true;
        state.Repeat = info.AutoRepeatMode == MediaPlaybackAutoRepeatMode.List ? 1 : info.AutoRepeatMode == MediaPlaybackAutoRepeatMode.Track ? 2 : 0;
        state.Title = track.Title ?? "";
        state.Artist = track.Artist ?? "";
        string key = state.Title + "\n" + state.Artist + "\n" + track.AlbumTitle;
        if (key != artFor) { artFor = key; artTries = 4; }
        // The cover often arrives a little after the title.
        if (artTries > 0) { artTries--; ReadArt(track.Thumbnail); }
        state.Art = art;
        return state;
    }

    private void ReadArt(IRandomAccessStreamReference source)
    {
        try
        {
            if (source == null) { art = null; artBytes = null; return; }
            byte[] bytes;
            using (var stream = Wait(source.OpenReadAsync()))
            using (var reader = new DataReader(stream.GetInputStreamAt(0)))
            {
                if (stream.Size == 0 || stream.Size > 20000000) return;
                bytes = new byte[Wait(reader.LoadAsync((uint)stream.Size))];
                reader.ReadBytes(bytes);
            }
            if (artBytes != null && bytes.SequenceEqual(artBytes)) return;
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelHeight = 88;
            image.StreamSource = new MemoryStream(bytes);
            image.EndInit();
            image.Freeze();
            artBytes = bytes;
            art = image;
        }
        catch (TimeoutException) { }
        catch (COMException) { }
        catch (IOException) { }
        catch (NotSupportedException) { art = null; artBytes = null; }
    }
}

// One app's volume, the same one the Windows volume mixer shows.
// Moving Spotify's own slider through its window brings Spotify to the front, so only the account connection does that.
internal sealed class AppVolume
{
    private readonly string app;
    private readonly Dictionary<uint, bool> known = new Dictionary<uint, bool>();
    private List<ISimpleAudioVolume> found = new List<ISimpleAudioVolume>();
    private int age;

    internal AppVolume(string appName) { app = appName; }
    internal void Forget() { found.Clear(); age = 0; known.Clear(); }

    private List<ISimpleAudioVolume> Sessions()
    {
        // Looked up again now and then, because the user can change speakers.
        if (found.Count > 0 && age-- > 0) return found;
        age = 5;
        if (known.Count > 200) known.Clear();
        var result = new List<ISimpleAudioVolume>();
        var devices = (IMMDeviceEnumerator)new MMDeviceEnumerator();
        IMMDeviceCollection outputs;
        devices.EnumAudioEndpoints(0, 1, out outputs);
        int count;
        outputs.GetCount(out count);
        for (int i = 0; i < count; i++)
        {
            IMMDevice device;
            outputs.Item(i, out device);
            var wanted = typeof(IAudioSessionManager2).GUID;
            object opened;
            if (device.Activate(ref wanted, 23, IntPtr.Zero, out opened) != 0) continue;
            IAudioSessionEnumerator sessions;
            if (((IAudioSessionManager2)opened).GetSessionEnumerator(out sessions) != 0) continue;
            int total;
            sessions.GetCount(out total);
            for (int j = 0; j < total; j++)
            {
                object session;
                if (sessions.GetSession(j, out session) != 0) continue;
                uint id;
                ((IAudioSessionControl2)session).GetProcessId(out id);
                if (id != 0 && Belongs(id)) result.Add((ISimpleAudioVolume)session);
            }
        }
        return found = result;
    }

    private bool Belongs(uint id)
    {
        bool yes;
        if (known.TryGetValue(id, out yes)) return yes;
        try { using (var process = Process.GetProcessById((int)id)) yes = process.ProcessName.Equals(app, StringComparison.OrdinalIgnoreCase); }
        catch (ArgumentException) { }
        catch (InvalidOperationException) { }
        return known[id] = yes;
    }

    internal void Read(SpotifyState state)
    {
        foreach (var session in Sessions())
        {
            float level;
            int muted;
            if (session.GetMasterVolume(out level) != 0 || session.GetMute(out muted) != 0) { Forget(); return; }
            state.HasVolume = true;
            state.Volume = Math.Max(state.Volume, level);
            state.Muted = muted != 0;
        }
    }

    internal void Set(double volume)
    {
        var none = Guid.Empty;
        foreach (var session in Sessions())
        {
            session.SetMasterVolume((float)volume, ref none);
            if (volume > 0) session.SetMute(0, ref none);
        }
    }

    // Full level, without ending a mute.
    internal void Raise()
    {
        var none = Guid.Empty;
        foreach (var session in Sessions()) session.SetMasterVolume(1, ref none);
    }

    internal void ToggleMute()
    {
        var none = Guid.Empty;
        var now = new SpotifyState();
        Read(now);
        foreach (var session in Sessions()) session.SetMute(now.Muted ? 0 : 1, ref none);
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] private class MMDeviceEnumerator { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator { [PreserveSig] int EnumAudioEndpoints(int flow, int states, out IMMDeviceCollection devices); }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int Item(int index, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice { [PreserveSig] int Activate(ref Guid id, int context, IntPtr options, [MarshalAs(UnmanagedType.IUnknown)] out object opened); }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionManager2
    {
        [PreserveSig] int GetAudioSessionControl(IntPtr id, int flags, out IntPtr control);
        [PreserveSig] int GetSimpleAudioVolume(IntPtr id, int flags, out IntPtr volume);
        [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator sessions);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionEnumerator
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object session);
    }

    // Only the process id is used. The others keep their places in the table.
    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionControl2
    {
        [PreserveSig] int GetState(out int state);
        [PreserveSig] int GetDisplayName(out IntPtr name);
        [PreserveSig] int SetDisplayName(IntPtr name, IntPtr context);
        [PreserveSig] int GetIconPath(out IntPtr path);
        [PreserveSig] int SetIconPath(IntPtr path, IntPtr context);
        [PreserveSig] int GetGroupingParam(out Guid group);
        [PreserveSig] int SetGroupingParam(IntPtr group, IntPtr context);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr events);
        [PreserveSig] int UnregisterAudioSessionNotification(IntPtr events);
        [PreserveSig] int GetSessionIdentifier(out IntPtr id);
        [PreserveSig] int GetSessionInstanceIdentifier(out IntPtr id);
        [PreserveSig] int GetProcessId(out uint id);
    }

    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISimpleAudioVolume
    {
        [PreserveSig] int SetMasterVolume(float level, ref Guid context);
        [PreserveSig] int GetMasterVolume(out float level);
        [PreserveSig] int SetMute(int muted, ref Guid context);
        [PreserveSig] int GetMute(out int muted);
    }
}
