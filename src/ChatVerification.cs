using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// Plays the part of Chrome over the real helper program and pipe. Nothing leaves this PC.
internal sealed partial class Noteleaf
{
    private static byte[] ChatFixture(int width, int height, bool handwriting)
    {
        var visual = new DrawingVisual();
        using (var draw = visual.RenderOpen())
        {
            draw.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, height));
            draw.DrawText(new FormattedText("Find the current in R1.", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI"), height / 11.0, Brushes.Black, 1), new Point(width * .06, height * .12));
            if (handwriting)
                for (int i = 0; i < 4; i++) draw.DrawLine(new Pen(Brushes.Firebrick, 5), new Point(width * .1, height * (.45 + i * .1)), new Point(width * .8, height * (.4 + i * .13)));
        }
        return PngBytes(RenderVisual(visual, new Size(width, height), 1));
    }

    private void VerifyChat(string folder, List<string> report, Section section)
    {
        string problem;
        Require(ChatSetup.CleanLink(" www.chatgpt.com/c/68aa-12?model=x ", false, out problem) == "https://chatgpt.com/c/68aa-12" && problem == null, "A chat address was not cleaned.");
        Require(ChatSetup.CleanLink("https://claude.ai/chat/9f", true, out problem) == "https://claude.ai/chat/9f", "A Claude chat was refused.");
        foreach (string bad in new[] { "https://claude.ai/chat/9f", "https://chatgpt.com/", "https://chatgpt.com/share/1", "https://chatgpt.com.evil.net/c/1", "http://chatgpt.com/c/1", "hello" })
            Require(ChatSetup.CleanLink(bad, false, out problem) == null && problem != null, "A wrong chat address was accepted: " + bad);

        string setup = Path.Combine(folder, "chrome setup");
        ChatSetup.WriteExtension(setup);
        Require(ChatSetup.Files.All(name => new FileInfo(Path.Combine(ChatSetup.ExtensionFolder(setup), name)).Length > 0), "The extension files are missing from the app.");
        var host = ChatFrames.Decode(File.ReadAllBytes(ChatSetup.WriteHost(setup)));
        Require((string)host["path"] == Assembly.GetExecutingAssembly().Location, "Chrome would start the wrong program.");

        OpenNote(section.Pages[0]);
        SetTool("Pen");
        InsertPicture(ChatFixture(600, 400, true), new Point(120, 60));
        var original = PageElements().Last(item => item.Kind == ObjectFilter.Image);
        byte[] originalBytes = ((Picture)original.Placement).Bytes;
        EscapeQuickTool();
        Require(chatBarState == "offer" && ClearableImage() != null, "Clear handwriting is not offered on a framed image.");
        ShowAsk(true);
        Require(AskOpen && !askSend.IsEnabled && askBox.Text.Length == 0 && askTarget.Text.Contains("Settings"), "The prompt box did not explain the missing link.");
        CloseAsk();

        string pipe = "Noteleaf.Test." + Guid.NewGuid().ToString("N");
        StartChatLink(pipe);
        var start = new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, "--chrome-link-test " + pipe)
            { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true };
        using (var helper = Process.Start(start))
        {
            var inbox = new System.Collections.Concurrent.ConcurrentQueue<Dictionary<string, object>>();
            var input = helper.StandardInput.BaseStream;
            new System.Threading.Thread(() =>
            {
                try { for (byte[] body = ChatFrames.Read(helper.StandardOutput.BaseStream); body != null; body = ChatFrames.Read(helper.StandardOutput.BaseStream)) inbox.Enqueue(ChatFrames.Decode(body)); }
                catch (Exception) { }
            }) { IsBackground = true }.Start();
            Action<Func<bool>, string> until = (test, message) =>
            {
                for (int i = 0; i < 200 && !test(); i++) RunFor(40);
                Require(test(), message);
            };
            Func<string, Dictionary<string, object>> next = type =>
            {
                Dictionary<string, object> found = null;
                until(delegate { Dictionary<string, object> item; while (found == null && inbox.TryDequeue(out item)) if (ChatFrames.Text(item, "type") == type) found = item; return found != null; }, "Chrome did not get: " + type);
                return found;
            };
            Action<object> send = message => ChatFrames.Write(input, ChatFrames.Encode(message));
            Func<Dictionary<string, object>, byte[]> parts = job => Convert.FromBase64String(string.Concat(Enumerable.Range(0, (int)job["parts"]).Select(i => (string)next("part")["data"])));
            Action<bool, string> write = (clear, text) =>
            {
                ShowAsk(clear);
                askBox.Text = text;
                until(() => askSend.IsEnabled, "The prompt could not be sent. " + askTarget.Text);
                Require(HandleAskKey(Key.Escape, ModifierKeys.None) && !AskOpen, "Escape did not close the prompt box.");
                ShowAsk(clear);
                Require(askBox.Text.Length == 0, "A prompt was filled in for the user.");
                askBox.Text = text;
                SendAsk();
            };
            try
            {
                while (!ChatFrames.Flag(next("app"), "open")) { }
                send(new { type = "state", version = "0.9", chatgpt = true, claude = false });
                Require((string)next("update")["version"] == ChatSetup.ExtensionVersion, "An old extension was not told to update.");
                until(delegate { return OldExtension; }, "An old extension was not noticed.");
                ShowAsk(true);
                Require(!askSend.IsEnabled && askTarget.Text.Contains("old version"), "An old extension could still be used.");
                RunFor(100);
                SavePng(Render((FrameworkElement)Content, 1), Path.Combine(folder, "Old extension.png"));
                CloseAsk();
                send(new { type = "state", version = ChatSetup.ExtensionVersion, chatgpt = true, claude = false });
                until(() => !OldExtension && chatServer.TabOn("chatgpt") && !chatServer.TabOn("claude"), "The tab was not reported.");

                // Nothing has to be turned on in Chrome, also when no chat is open yet
                ShowAsk(true);
                Require(askSend.IsEnabled && askTarget.Text.Contains("chat you used last"), "An open chat is not used by itself.");
                send(new { type = "state", version = ChatSetup.ExtensionVersion, chatgpt = false, claude = false });
                until(() => askSend.IsEnabled && askTarget.Text.Contains("new ChatGPT chat"), "Without an open chat, nothing can be sent.");
                CloseAsk();
                send(new { type = "state", version = ChatSetup.ExtensionVersion, chatgpt = true, claude = false });
                until(() => chatServer.TabOn("chatgpt"), "An opened chat was not noticed.");

                // The section has no chat, so the open one is used. Then ✗ and ✓.
                foreach (bool keep in new[] { false, true })
                {
                    int history = undo.Count;
                    write(true, "remove the pen marks\nkeep the print");
                    var job = next("ask");
                    Require((string)job["site"] == "chatgpt" && job["link"] == null && (string)job["kind"] == "clear" && (bool)job["send"] && !(bool)job["show"] &&
                        (string)job["prompt"] == "remove the pen marks\nkeep the print", "The image request is wrong.");
                    Require(parts(job).SequenceEqual(originalBytes), "The image sent is not the selected image.");
                    string id = (string)job["id"];
                    send(new { type = "status", id, state = "sent" });
                    until(() => chatBarState == "working", "The page does not show that ChatGPT is working.");
                    if (keep)
                    {
                        send(new { type = "status", id, state = "look", text = "visible | img 1x1" });
                        until(() => chatBarState == "look" && File.ReadAllText(Path.Combine(ChatHome, "chrome-link.log")).Contains("img 1x1"), "The user was not asked to look at the tab.");
                    }
                    send(new { type = "image", id = "someone else", data = "AAAA" });
                    // Another shape than the original, as ChatGPT often sends
                    byte[] cleaned = ChatFixture(500, 500, false);
                    send(new { type = "image", id, data = Convert.ToBase64String(cleaned) });
                    until(() => chatBarState == "review", "The cleaned image did not arrive.");
                    Require(undo.Count == history && ReferenceEquals(((Picture)ChatPicture().Placement).Bytes, originalBytes), "The image changed before it was accepted.");
                    if (!keep)
                        foreach (bool dark in new[] { false, true })
                        {
                            UseAppearance(dark ? "Dark" : "Light");
                            RunFor(150);
                            SavePng(Render((FrameworkElement)Content, 1), Path.Combine(folder, "Cleaned image" + (dark ? " dark.png" : " light.png")));
                        }
                    Click(((StackPanel)chatBar.Child).Children.OfType<Button>().ElementAt(keep ? 0 : 1));
                    var now = PageElements().Last(item => item.Kind == ObjectFilter.Image).PictureCopy();
                    Require(chatJob == null && now.Bytes.SequenceEqual(keep ? cleaned : originalBytes) && undo.Count == history + (keep ? 1 : 0), keep ? "✓ did not replace the image." : "✗ changed the image.");
                    if (keep) Require(Math.Abs(now.Width / now.Height - 1) < .02, "The cleaned image was stretched.");
                }
                Travel(undo, redo);
                Require(ReferenceEquals(((Picture)PageElements().Last(item => item.Kind == ObjectFilter.Image).Placement).Bytes, originalBytes), "Undo did not bring the original image back.");

                // Linked chats of the section
                Func<Button> rowButton = () => FindPenControl<Button>(sectionList, "Chats for " + section.Title);
                Click(rowButton());
                var chats = (StackPanel)((StackPanel)((Border)popover.Child).Child).Children[1];
                Clipboard.SetText("https://claude.ai/chat/course-2");
                Click(FindPenControl<Button>(chats, "Paste chat for clearing handwriting"));
                Require(section.ClearChat == null && chats.Children.Count == 3, "A Claude chat was accepted for clearing images.");
                Click(FindPenControl<Button>(chats, "Paste chat for checking solutions"));
                Require(section.CheckChat == "https://claude.ai/chat/course-2" && popover.IsOpen && rowButton() != null, "The copied chat was not linked from the section row.");
                Click(FindPenControl<Button>(chats, "Unlink chat for checking solutions"));
                Require(section.CheckChat == null, "A chat was not unlinked.");
                SaveChatLinks(section, "", "https://claude.ai/chat/course-2");
                RebuildSections();
                foreach (bool dark in new[] { false, true })
                {
                    ClosePopover();
                    UseAppearance(dark ? "Dark" : "Light");
                    RunFor(120);
                    Click(rowButton());
                    RunFor(200);
                    SavePopover(this, Path.Combine(folder, "Section chats" + (dark ? " dark.png" : " light.png")));
                    SavePng(Render((FrameworkElement)Content, 1), Path.Combine(folder, "Section rows" + (dark ? " dark.png" : " light.png")));
                }
                Require(SaveChatLinks(section, "", "") == null, "The links were not cleared.");
                ClosePopover();
                Require(SaveChatLinks(section, "https://claude.ai/chat/1", "") != null && section.ClearChat == null, "Claude was accepted for clearing images.");
                Require(SaveChatLinks(section, "https://chatgpt.com/c/clear-1", "https://claude.ai/chat/course-1") == null, "The chat links were not saved.");
                foreach (bool whole in new[] { false, true })
                {
                    askWholePage = whole;
                    write(false, "check my work");
                    var job = next("ask");
                    Require((string)job["site"] == "claude" && (string)job["link"] == "https://claude.ai/chat/course-1" && !(bool)job["send"] && (bool)job["show"], "The solution did not go to the linked chat.");
                    var picture = DecodeImage(parts(job));
                    Require(picture.PixelWidth > 200 && picture.PixelHeight > 200, "The page picture is empty.");
                    send(new { type = "status", id = (string)job["id"], state = "filled" });
                    until(() => chatJob == null, "The request did not end.");
                    Require(clipboardNoticeText.Text == "Ready in Claude", "The user was not told to press Send in Claude.");
                }
                write(true, "");
                var failing = next("ask");
                Require((string)failing["prompt"] == "", "An image without a prompt was not sent as it is.");
                Require((string)failing["link"] == "https://chatgpt.com/c/clear-1", "The image did not go to the linked chat.");
                parts(failing);
                send(new { type = "status", id = (string)failing["id"], state = "error", text = "ChatGPT answered without a picture." });
                until(() => chatJob == null && clipboardNoticeDetail.Text.Contains("without a picture"), "An error from Chrome was not shown.");
                write(true, "and stop");
                string stopped = (string)next("ask")["id"];
                until(() => chatBarState == "sending", "Sending is not shown.");
                CancelChat();
                Require((string)next("cancel")["id"] == stopped && chatBarState == "offer", "Stopping did not reach Chrome.");

                // Links are saved with the notebook
                Require(Save(), "The notebook did not save.");
                var saved = File.ReadAllText(dataFile);
                Require(saved.Contains("<CheckChat>https://claude.ai/chat/course-1</CheckChat>"), "The chat links are not in the notebook.");
                foreach (bool dark in new[] { false, true })
                {
                    string theme = dark ? " dark.png" : " light.png";
                    UseAppearance(dark ? "Dark" : "Light");
                    foreach (bool clear in new[] { true, false })
                    {
                        ShowAsk(clear);
                        RunFor(150);
                        SavePng(Render((FrameworkElement)Content, 1), Path.Combine(folder, (clear ? "Ask clear" : "Ask check") + theme));
                        CloseAsk();
                    }
                    verificationPreviewFolder = Path.Combine(folder, dark ? "dark" : "light");
                    Directory.CreateDirectory(verificationPreviewFolder);
                    ShowSettings("ChatGPT and Claude");
                    ShowChatLinks(section);
                    verificationPreviewFolder = null;
                }

                // Screenshots from Chrome: added to the open page at their size on screen, undone in one step, refused without a page
                int before = PageElements().Count(), steps = undo.Count;
                byte[] shot = ChatFixture(500, 300, false);
                send(new { type = "shot", id = "s1", data = Convert.ToBase64String(shot), scale = 1.25 });
                string placed = (string)next("placed")["text"];
                var added = PageElements().Last(item => item.Kind == ObjectFilter.Image).PictureCopy();
                Require(placed.Contains(DisplayTitle(current)) && PageElements().Count() == before + 1 && undo.Count == steps + 1 && added.Bytes.SequenceEqual(shot), "The screenshot from Chrome was not added.");
                Require(Math.Abs(added.Width - 400) < .5 && Math.Abs(added.Height - 240) < .5, "The screenshot does not have its size on screen.");
                RunFor(100);
                SavePng(Render((FrameworkElement)Content, 1), Path.Combine(folder, "Screenshot from Chrome.png"));
                Travel(undo, redo);
                Require(PageElements().Count() == before, "Undo did not take the screenshot away.");
                send(new { type = "shot", id = "s2", data = "AAAA", scale = 1 });
                Require(((string)next("placed")["text"]).Contains("not added") && PageElements().Count() == before, "A broken screenshot was accepted.");
                ShowLibrary("All", null);
                send(new { type = "shot", id = "s3", data = Convert.ToBase64String(shot), scale = 1 });
                Require(((string)next("placed")["text"]).Contains("Open a page") && PageElements().Count() == before, "A screenshot went to a page that is not open.");
                CloseLibrary();
            }
            finally { input.Close(); }
            Require(helper.WaitForExit(3000), "The helper stayed open after Chrome closed.");
            until(() => !chatServer.Connected, "The closed link still looks open.");
        }
        StopChatLink();
        SaveChatLinks(section, "", "");
        SetTool("Pen");
        report.Add("Screenshots, Clear handwriting and Check solution passed over the real Chrome helper: own prompt, linked chats, ✓, ✗, undo, errors, stop, and links saved per section.");
    }
}
