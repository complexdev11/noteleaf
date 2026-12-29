using System;
using System.IO;
using System.Globalization;
using System.Linq;

internal static class NotebookFiles
{
    internal static string Pending(string path) { return path + ".pending"; }
    internal static string HistoryFolder(string path) { return path + ".versions"; }

    internal static string[] History(string path)
    {
        var folder = HistoryFolder(path);
        return !Directory.Exists(folder) ? new string[0] :
            Directory.GetFiles(folder, "version-*.noteleaf").Where(file =>
            {
                long ticks;
                var stem = Path.GetFileNameWithoutExtension(file);
                return stem.Length == 27 && long.TryParse(stem.Substring(8), NumberStyles.None, CultureInfo.InvariantCulture, out ticks);
            }).OrderByDescending(file => file, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    internal static void Publish(string path, string backup, Action<Stream> write, Action checkpoint = null)
    {
        string pending = Pending(path);
        Write(pending, null, write);
        if (checkpoint != null) checkpoint();
        if (File.Exists(path)) File.Replace(pending, path, backup);
        else File.Move(pending, path);
    }

    internal static void Archive(string path, DateTime now)
    {
        if (!File.Exists(path)) return;
        var history = History(path);
        if (history.Length > 0 && now - File.GetLastWriteTimeUtc(history[0]) < TimeSpan.FromMinutes(5)) return;
        var archive = Path.Combine(HistoryFolder(path), "version-" + now.Ticks.ToString("D19", CultureInfo.InvariantCulture) + ".noteleaf");
        Write(archive, null, stream =>
        {
            using (var source = File.OpenRead(path)) source.CopyTo(stream);
        });
        foreach (var oldest in History(path).Skip(8))
        {
            try { File.Delete(oldest); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    public static void Write(string path, string backup, Action<Stream> write)
    {
        string target = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(target));
        string temporary = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                write(stream);
                stream.Flush(true);
            }
            if (File.Exists(target)) File.Replace(temporary, target, backup);
            else File.Move(temporary, target);
        }
        finally
        {
            try { File.Delete(temporary); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
