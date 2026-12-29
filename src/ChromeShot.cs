using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

// Screenshots taken in Chrome with the Noteleaf extension. They go to the page that is open.
internal sealed partial class Noteleaf
{
    private void ReceiveShot(Dictionary<string, object> message, byte[] bytes, BitmapSource preview, string problem)
    {
        string id = ChatFrames.Text(message, "id");
        if (problem != null) { AnswerShot(id, "The screenshot was not added. " + problem); return; }
        if (current == null || LibraryOpen)
        {
            ShowClipboardNotice("Screenshot not added", "Open a page first, then take it again.");
            AnswerShot(id, "Open a page in Noteleaf first, then take the screenshot again.");
            return;
        }
        if (canvas.IsStylusCaptureWithin || canvas.IsMouseCaptureWithin)
        {
            // A stroke is never interrupted.
            var later = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            later.Tick += delegate { later.Stop(); ReceiveShot(message, bytes, preview, null); };
            later.Start();
            return;
        }
        try
        {
            object value;
            double scale = message.TryGetValue("scale", out value) && value != null ? Convert.ToDouble(value, CultureInfo.InvariantCulture) : 1;
            // On a screen with scaling, the picture keeps the size it had there.
            InsertPicture(bytes, null, scale >= .5 && scale <= 5 ? scale : 1);
            ShowClipboardNotice("Screenshot added", "From Chrome", preview);
            AnswerShot(id, "Added to “" + DisplayTitle(current) + "” in Noteleaf.");
        }
        catch (Exception error)
        {
            SetStatus("Could not add the screenshot. " + error.Message);
            AnswerShot(id, "The screenshot was not added. " + error.Message);
        }
    }

    private void AnswerShot(string id, string text)
    {
        var server = chatServer;
        if (server != null) Task.Run(delegate { server.SendAll(new { type = "placed", id, text }); });
    }
}
