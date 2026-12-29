using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Xml;

internal sealed partial class Noteleaf
{
    private bool storageRecovery;
    private long editGeneration, savedGeneration, issuedRevision;
    private DateTime dirtySince, lastEdit, retryAfter;
    private Task<SaveResult> pendingSave;

    private sealed class SaveResult
    {
        internal long Generation;
        internal Notebook Snapshot;
        internal Exception Error;
        internal bool HistoryUnavailable;
    }

    private static Notebook LoadNotebookFile(string path)
    {
        using (var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
        using (var reader = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit }))
            return (Notebook)Serializer.Deserialize(reader);
    }

    private static void CheckNotebookVersion(Notebook value)
    {
        if (value.FormatVersion > NotebookFormat)
            throw new NotSupportedException("This notebook was saved by a newer version of Noteleaf. Open it in that version to protect your notes.");
    }

    private static bool PositiveFinite(double value) { return value > 0 && !double.IsInfinity(value); }

    private static void ValidateNotebook(Notebook notebook)
    {
        if (notebook.Sections.Count == 0 && notebook.Pages.Count == 0 && notebook.DeletedPages.Count == 0)
            throw new InvalidDataException("The notebook has no sections or pages.");
        var pages = notebook.Pages.Concat(notebook.Sections.SelectMany(section => section.Pages))
            .Concat(notebook.DeletedPages.Select(entry => entry.Page));
        foreach (var page in pages)
        {
            if (page == null || page.Content == null || !PositiveFinite(page.Content.Width) || !PositiveFinite(page.Content.Height))
                throw new InvalidDataException("A notebook page has an invalid size.");
            var content = page.Content;
            if (content.StoredInk != null) content.StoredInk.Restore();
            foreach (var picture in content.Pictures)
            {
                if (picture.Bytes == null || picture.Bytes.Length == 0 || !PositiveFinite(picture.Width) || !PositiveFinite(picture.Height))
                    throw new InvalidDataException("A notebook image is invalid.");
                DecodeImage(picture.Bytes);
            }
        }
    }

    private static Notebook ReadCandidate(string candidate, out bool exists)
    {
        Notebook value;
        exists = true;
        try { value = LoadNotebookFile(candidate); }
        catch (FileNotFoundException) { exists = false; return null; }
        catch (DirectoryNotFoundException) { exists = false; return null; }
        catch (InvalidOperationException) { return null; }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }

        // A newer primary or pending checkpoint must never be overwritten by an
        // older application, even if a readable backup is available.
        if (value == null) return null;
        CheckNotebookVersion(value);
        try { ValidateNotebook(value); }
        catch (ArgumentException) { return null; }
        catch (InvalidOperationException) { return null; }
        catch (InvalidDataException) { return null; }
        catch (IOException) { return null; }
        catch (NotSupportedException) { return null; }
        catch (System.Runtime.InteropServices.ExternalException) { return null; }
        return value;
    }

    private Notebook ReadNotebook()
    {
        bool primaryExists, pendingExists;
        var currentBook = ReadCandidate(dataFile, out primaryExists);
        var pendingBook = ReadCandidate(NotebookFiles.Pending(dataFile), out pendingExists);
        bool any = primaryExists || pendingExists;
        if (pendingBook != null && (currentBook == null || pendingBook.Revision > currentBook.Revision))
        {
            currentBook = pendingBook;
            storageRecovery = true;
        }
        if (currentBook == null)
        {
            var paths = new List<string> { dataFile + ".bak" };
            paths.AddRange(NotebookFiles.History(dataFile));
            for (int version = NotebookFormat; version >= 3; version--) paths.Add(dataFile + ".pre-v" + version + ".bak");
            if (Path.GetFileName(dataFile).Equals("notebook-v2.xml", StringComparison.OrdinalIgnoreCase))
            {
                string legacy = Path.Combine(Path.GetDirectoryName(dataFile), "notebook.xml");
                paths.Add(legacy);
                paths.Add(legacy + ".bak");
            }
            foreach (string path in paths)
            {
                bool exists;
                currentBook = ReadCandidate(path, out exists);
                any |= exists;
                if (currentBook == null) continue;
                storageRecovery = true;
                break;
            }
        }
        if (currentBook == null)
        {
            if (any) throw new NotSupportedException("Noteleaf could not read the notebook or a recovery copy. The files were kept at " +
                Path.GetDirectoryName(dataFile) + ".");
            return CreateExampleNotebook();
        }
        if (currentBook.Sections.Count == 0)
        {
            currentBook.Sections.Add(new Section { Pages = currentBook.Pages, ActivePage = currentBook.ActiveIndex });
            currentBook.Pages = new List<Note>();
            currentBook.ActiveIndex = 0;
        }
        currentBook.Tools.FillPresets();
        var penIds = new HashSet<string>();
        foreach (var pen in currentBook.Tools.Pens)
            if (string.IsNullOrEmpty(pen.ToolbarId) || !penIds.Add(pen.ToolbarId))
                penIds.Add(pen.ToolbarId = Guid.NewGuid().ToString("N"));
        if (currentBook.Capture == null) currentBook.Capture = new CapturePreferences();
        currentBook.Tools.InitializeGestures();
        currentBook.Tools.ActivePen = Math.Max(0, Math.Min(currentBook.Tools.ActivePen, currentBook.Tools.Pens.Count - 1));
        issuedRevision = currentBook.Revision;
        return currentBook;
    }

    private void ScheduleSave()
    {
        if (editGeneration == savedGeneration) dirtySince = DateTime.UtcNow;
        editGeneration++;
        lastEdit = DateTime.UtcNow;
        saveStatus.Text = "Saving…";
        saveTimer.Start();
    }

    private void AutosaveTick(object sender, EventArgs e)
    {
        if (pendingSave != null)
        {
            if (!pendingSave.IsCompleted) return;
            CompleteSave();
        }
        if (editGeneration == savedGeneration) { saveTimer.Stop(); return; }
        if (canvas.IsStylusCaptureWithin || canvas.IsMouseCaptureWithin) return;
        DateTime now = DateTime.UtcNow;
        if (now < retryAfter || (now - lastEdit).TotalMilliseconds < 480 && (now - dirtySince).TotalSeconds < 4) return;
        StartSave();
    }

    private void StartSave()
    {
        var snapshot = book.CaptureForSave();
        snapshot.FormatVersion = NotebookFormat;
        snapshot.Revision = ++issuedRevision;
        snapshot.SavedUtc = DateTime.UtcNow;
        var result = new SaveResult { Generation = editGeneration, Snapshot = snapshot };
        bool restoring = storageRecovery;
        int priorFormat = book.FormatVersion;
        string path = dataFile;
        pendingSave = Task.Run(() =>
        {
            try
            {
                string preUpgrade = path + ".pre-v" + NotebookFormat + ".bak";
                string backup = restoring ? path + ".recovery-" + snapshot.SavedUtc.Ticks :
                    priorFormat < NotebookFormat && !File.Exists(preUpgrade) ? preUpgrade : path + ".bak";
                if (!restoring)
                {
                    try { NotebookFiles.Archive(path, snapshot.SavedUtc); }
                    catch (IOException) { result.HistoryUnavailable = true; }
                    catch (UnauthorizedAccessException) { result.HistoryUnavailable = true; }
                }
                NotebookFiles.Publish(path, backup, stream => Serializer.Serialize(stream, snapshot));
            }
            catch (Exception error) { result.Error = error; }
            return result;
        });
    }

    private bool CompleteSave()
    {
        SaveResult result = pendingSave.GetAwaiter().GetResult();
        pendingSave = null;
        if (result.Error != null)
        {
            retryAfter = DateTime.UtcNow.AddSeconds(3);
            saveStatus.Text = "Save failed · retrying";
            SetStatus("Could not save the notebook. " + result.Error.Message);
            return false;
        }
        book.FormatVersion = result.Snapshot.FormatVersion;
        book.Revision = result.Snapshot.Revision;
        book.SavedUtc = result.Snapshot.SavedUtc;
        savedGeneration = result.Generation;
        storageRecovery = false;
        retryAfter = DateTime.MinValue;
        saveStatus.Text = editGeneration == savedGeneration ? "Saved locally" : "Saving…";
        if (result.HistoryUnavailable) SetStatus("Notebook saved. A dated version could not be archived.");
        return true;
    }

    private bool Save()
    {
        if (pendingSave != null) CompleteSave();
        if (editGeneration == savedGeneration) return true;
        StartSave();
        return CompleteSave();
    }

    private void EnsureExportDestination(string path)
    {
        var destination = Path.GetFullPath(path);
        var notebook = Path.GetFullPath(dataFile);
        if (destination.Equals(notebook, StringComparison.OrdinalIgnoreCase) ||
            destination.StartsWith(notebook + ".", StringComparison.OrdinalIgnoreCase) ||
            Path.GetFileName(notebook).Equals("notebook-v2.xml", StringComparison.OrdinalIgnoreCase) &&
            (destination.Equals(Path.Combine(Path.GetDirectoryName(notebook), "notebook.xml"), StringComparison.OrdinalIgnoreCase) ||
             destination.Equals(Path.Combine(Path.GetDirectoryName(notebook), "notebook.xml.bak"), StringComparison.OrdinalIgnoreCase)))
            throw new IOException("Choose a filename outside the active notebook and its recovery files.");
    }

    private void ShowSavedVersions(Window owner)
    {
        var paths = new[] { dataFile + ".bak" }.Concat(NotebookFiles.History(dataFile))
            .Concat(Enumerable.Range(3, NotebookFormat - 2).Reverse().Select(version => dataFile + ".pre-v" + version + ".bak"))
            .Where(File.Exists).ToArray();
        var panel = new StackPanel { Margin = new Thickness(22) };
        var dialog = ToolWindow("Saved notebook versions", panel, 590, 470);
        dialog.Owner = owner;
        ReviewStatus(panel, "Save a previous version as an editable copy. Use Import notebook to bring its pages into your current notebook.");
        var versions = new ListBox { Height = 220, Background = White, BorderBrush = Line, Foreground = Ink,
            Margin = new Thickness(0, 12, 0, 0) };
        versions.ItemsSource = paths.Select(file =>
            (file == dataFile + ".bak" ? "Previous save" : Path.GetExtension(file) == ".bak" ? "Before upgrade" : "Dated version") +
            "  ·  " + File.GetLastWriteTime(file).ToString("g", CultureInfo.CurrentCulture)).ToArray();
        panel.Children.Add(versions);
        var message = ReviewStatus(panel, paths.Length == 0 ? "Previous versions appear after the next save." : "");
        var copy = ReviewAction(panel, "Save version as editable copy…", true, delegate
        {
            if (versions.SelectedIndex < 0) return;
            try
            {
                string source = paths[versions.SelectedIndex];
                var value = LoadNotebookFile(source);
                CheckNotebookVersion(value);
                ValidateNotebook(value);
                var destination = new Microsoft.Win32.SaveFileDialog
                    { Filter = "Editable Noteleaf notebook|*.noteleaf", FileName = "Noteleaf recovered version" };
                if (destination.ShowDialog(dialog) != true) return;
                EnsureExportDestination(destination.FileName);
                NotebookFiles.Write(destination.FileName, null, stream => Serializer.Serialize(stream, value));
                message.Text = "Editable version saved.";
            }
            catch (Exception error) { message.Text = "Could not save this version. " + error.Message; }
        });
        copy.IsEnabled = false;
        versions.SelectionChanged += delegate { copy.IsEnabled = versions.SelectedIndex >= 0; };
        dialog.ShowDialog();
    }
}
