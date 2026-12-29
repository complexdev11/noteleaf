using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Media.Imaging;

internal sealed class SpotifySong
{
    internal string Uri, Title, Artist, Cover;
}

// Songs, or the reason why there are none.
internal sealed class SpotifySongs
{
    internal List<SpotifySong> Songs = new List<SpotifySong>();
    internal SpotifySong Current;
    internal string Problem;
}

// The queue and the song search of the connected account. Answers come on a background thread.
internal sealed partial class SpotifyAccount
{
    private sealed class SongSearch { internal string Text; internal Action<SpotifySongs> Done; }

    private readonly ConcurrentQueue<Action> jobs = new ConcurrentQueue<Action>();
    private readonly Dictionary<string, BitmapSource> covers = new Dictionary<string, BitmapSource>();
    private BlockingCollection<KeyValuePair<string, Action<BitmapSource>>> coverJobs;
    private SongSearch search;

    private void Work(Action job) { jobs.Enqueue(job); wake.Set(); }

    internal void Queue(Action<SpotifySongs> done)
    {
        Work(delegate { done(ReadQueue()); });
    }

    private SpotifySongs ReadQueue()
    {
        SpotifySong current = null;
        var songs = Songs("GET", "/v1/me/player/queue", delegate(Dictionary<string, object> values)
        {
            object value;
            if (values.TryGetValue("currently_playing", out value) && value is Dictionary<string, object>) current = ToSong((Dictionary<string, object>)value);
            return values.TryGetValue("queue", out value) ? value : null;
        });
        songs.Current = current;
        return songs;
    }

    // Only the newest search is sent when the user types faster than Spotify answers.
    internal void Search(string text, Action<SpotifySongs> done)
    {
        Interlocked.Exchange(ref search, new SongSearch { Text = text, Done = done });
        Work(delegate
        {
            var next = Interlocked.Exchange(ref search, null);
            if (next == null) return;
            next.Done(Songs("GET", "/v1/search?type=track&limit=10&q=" + Uri.EscapeDataString(next.Text), delegate(Dictionary<string, object> values)
            {
                object tracks;
                var page = values.TryGetValue("tracks", out tracks) ? tracks as Dictionary<string, object> : null;
                return page != null && page.TryGetValue("items", out tracks) ? tracks : null;
            }));
        });
    }

    // Answers with what went wrong, or nothing.
    internal void Add(string song, Action<string> done)
    {
        Work(delegate
        {
            done(AddToQueue(song));
        });
    }

    private const string Idle = "Play something in Spotify first.";

    private string Command(string method, string path, string body = null)
    {
        string target;
        lock (gate) target = device;
        if (target != null) path += (path.IndexOf('?') < 0 ? "?" : "&") + "device_id=" + Uri.EscapeDataString(target);
        return Songs(method, path, null, body).Problem;
    }

    private string AddToQueue(string song) { return Command("POST", "/v1/me/player/queue?uri=" + Uri.EscapeDataString(song)); }

    // Plays a song now. Place is its row in the queue, or -1 for a song that was searched for.
    internal void Play(string song, int place, bool paused, Action<string> done) { Work(delegate { done(PlayNow(song, place, paused)); }); }

    // Spotify's own "play this song" drops the playlist that is playing. Going through the queue keeps it.
    private string PlayNow(string song, int place, bool paused)
    {
        var queue = ReadQueue();
        if (queue.Problem != null) return queue.Problem;
        if (place >= 0)
        {
            // The queue can have moved on since it was shown.
            int at = -1;
            for (int i = 0; i < queue.Songs.Count; i++)
                if (queue.Songs[i].Uri == song && (at < 0 || Math.Abs(i - place) < Math.Abs(at - place))) at = i;
            if (at >= 0)
            {
                string stuck = SkipTo(song, at, paused);
                return stuck == Idle ? PlayAlone(song) : stuck;
            }
        }
        int before = queue.Songs.Count(item => item.Uri == song), first = queue.Songs.FindIndex(item => item.Uri == song);
        string problem = AddToQueue(song);
        if (problem == Idle) return PlayAlone(song);
        if (problem != null) return problem;
        for (int attempt = 0; attempt < 6 && !stopped; attempt++)
        {
            Thread.Sleep(attempt == 0 ? 120 : 300);
            queue = ReadQueue();
            if (queue.Problem != null) return queue.Problem;
            int at = queue.Songs.FindIndex(item => item.Uri == song);
            if (at < 0 || first >= 0 && at >= first && queue.Songs.Count(item => item.Uri == song) <= before) continue;
            if (at > 10) break;
            // Songs the user queued earlier stand in front of it. They go back in, in the same order.
            var waiting = queue.Songs.Take(at).Select(item => item.Uri).ToList();
            problem = SkipTo(song, at, paused);
            foreach (string item in waiting) if (problem == null) problem = AddToQueue(item);
            return problem;
        }
        return PlayAlone(song);
    }

    private string PlayAlone(string song)
    {
        return Command("PUT", "/v1/me/player/play", "{\"uris\":[" + new JavaScriptSerializer().Serialize(song) + "]}");
    }

    private string SkipTo(string song, int at, bool paused)
    {
        for (int round = 0; round < 2; round++)
        {
            for (int i = 0; i <= at; i++)
            {
                string problem = Command("POST", "/v1/me/player/next");
                if (problem != null) return problem;
                if (i < at) Thread.Sleep(80);
            }
            // Refused when it already plays, which is fine.
            if (paused && round == 0) Command("PUT", "/v1/me/player/play");
            int left = -1;
            for (int look = 0; look < 4 && !stopped; look++)
            {
                Thread.Sleep(300);
                var now = ReadQueue();
                if (now.Problem != null || now.Current != null && now.Current.Uri == song) return null;
                left = now.Songs.FindIndex(item => item.Uri == song);
            }
            // Spotify can drop one of several quick skips.
            if (left < 0 || left >= at) return null;
            at = left;
        }
        return null;
    }

    private SpotifySongs Songs(string method, string path, Func<Dictionary<string, object>, object> pick, string body = null)
    {
        var result = new SpotifySongs();
        if (!SignedIn) { result.Problem = "Spotify is not connected."; return result; }
        if (DateTime.UtcNow < waitUntil || !EnsureAccess()) { result.Problem = Status; return result; }
        var reply = Request(method, path, body);
        if (reply.Code < 200 || reply.Code >= 300)
        {
            if (reply.Code == 429) Pause(Math.Max(reply.Wait, 5));
            result.Problem = reply.Code == 404 ? Idle : reply.Code == 429 ? "Spotify asks to wait a little. Try again soon." :
                reply.Code == 0 ? "No connection to Spotify." : reply.Code == -1 ? Status : "Spotify refused (" + reply.Code + ").";
            return result;
        }
        if (pick == null) return result;
        var items = pick(reply.Values()) as object[];
        if (items == null) return result;
        foreach (var item in items.OfType<Dictionary<string, object>>())
        {
            var song = ToSong(item);
            if (song.Title.Length > 0) result.Songs.Add(song);
        }
        return result;
    }

    private static SpotifySong ToSong(Dictionary<string, object> item)
    {
        var song = new SpotifySong { Uri = Text(item, "uri"), Title = Text(item, "name") };
        object value;
        var album = item.TryGetValue("album", out value) ? value as Dictionary<string, object> : null;
        var show = item.TryGetValue("show", out value) ? value as Dictionary<string, object> : null;
        song.Artist = item.TryGetValue("artists", out value) && value is object[]
            ? string.Join(", ", ((object[])value).OfType<Dictionary<string, object>>().Select(artist => Text(artist, "name"))) : show == null ? "" : Text(show, "name");
        var images = (album ?? item).TryGetValue("images", out value) ? value as object[] : null;
        // Widest first, so the last one is the smallest.
        var small = images == null ? null : images.OfType<Dictionary<string, object>>().LastOrDefault();
        if (small != null) song.Cover = Text(small, "url");
        return song;
    }

    // Covers come from Spotify's own picture servers and nowhere else.
    internal void Cover(string address, Action<BitmapSource> done)
    {
        if (string.IsNullOrEmpty(address)) return;
        Uri place;
        if (!Uri.TryCreate(address, UriKind.Absolute, out place) || !address.StartsWith(api + "/", StringComparison.Ordinal) &&
            !(place.Scheme == "https" && (place.Host.EndsWith(".scdn.co", StringComparison.OrdinalIgnoreCase) || place.Host.EndsWith(".spotifycdn.com", StringComparison.OrdinalIgnoreCase)))) return;
        BitmapSource ready;
        lock (covers) covers.TryGetValue(address, out ready);
        if (ready != null) { done(ready); return; }
        if (coverJobs == null)
        {
            coverJobs = new BlockingCollection<KeyValuePair<string, Action<BitmapSource>>>();
            new Thread(LoadCovers) { IsBackground = true, Name = "Noteleaf Spotify covers", Priority = ThreadPriority.BelowNormal }.Start();
        }
        coverJobs.Add(new KeyValuePair<string, Action<BitmapSource>>(address, done));
    }

    // Covers of lists that are gone are not worth loading.
    internal void ForgetCovers()
    {
        KeyValuePair<string, Action<BitmapSource>> job;
        if (coverJobs != null) while (coverJobs.TryTake(out job)) { }
    }

    private void LoadCovers()
    {
        while (!stopped)
        {
            KeyValuePair<string, Action<BitmapSource>> job;
            if (!coverJobs.TryTake(out job, 2000)) continue;
            BitmapSource image;
            lock (covers) covers.TryGetValue(job.Key, out image);
            if (image == null)
            {
                try
                {
                    var request = (HttpWebRequest)WebRequest.Create(job.Key);
                    request.Timeout = request.ReadWriteTimeout = 6000;
                    request.AllowAutoRedirect = false;
                    request.UserAgent = "Noteleaf";
                    var bytes = new MemoryStream();
                    using (var response = request.GetResponse())
                    using (var stream = response.GetResponseStream())
                    {
                        var buffer = new byte[16384];
                        int count;
                        while (bytes.Length < 4000000 && (count = stream.Read(buffer, 0, buffer.Length)) > 0) bytes.Write(buffer, 0, count);
                    }
                    bytes.Position = 0;
                    var loaded = new BitmapImage();
                    loaded.BeginInit();
                    loaded.CacheOption = BitmapCacheOption.OnLoad;
                    loaded.DecodePixelHeight = 72;
                    loaded.StreamSource = bytes;
                    loaded.EndInit();
                    loaded.Freeze();
                    image = loaded;
                    lock (covers) { if (covers.Count > 200) covers.Clear(); covers[job.Key] = image; }
                }
                // A missing cover leaves the note symbol.
                catch (WebException) { continue; }
                catch (IOException) { continue; }
                catch (NotSupportedException) { continue; }
                catch (InvalidOperationException) { continue; }
                catch (System.Runtime.InteropServices.COMException) { continue; }
            }
            job.Value(image);
        }
    }
}
