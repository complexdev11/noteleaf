using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal static class ScreenshotClipboard
{
    private const uint DibFormat = 8;
    private const uint Moveable = 2;

    [DllImport("user32.dll", SetLastError = true)] private static extern bool OpenClipboard(IntPtr window);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool EmptyClipboard();
    [DllImport("user32.dll", SetLastError = true)] private static extern bool CloseClipboard();
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetClipboardData(uint format, IntPtr memory);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern uint RegisterClipboardFormat(string name);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr GlobalAlloc(uint flags, UIntPtr bytes);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr GlobalLock(IntPtr memory);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(IntPtr memory);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalFree(IntPtr memory);

    internal static void Publish(IntPtr owner, BitmapSource image, byte[] png)
    {
        try
        {
            var data = new DataObject();
            data.SetImage(image);
            using (var stream = new MemoryStream(png, false))
            {
                data.SetData("PNG", stream, false);
                Clipboard.SetDataObject(data, true);
            }
        }
        catch (ExternalException) { Copy(owner, png, DeviceIndependentBitmap(image)); }
        catch (UnauthorizedAccessException) { Copy(owner, png, DeviceIndependentBitmap(image)); }
    }

    public static byte[] DeviceIndependentBitmap(BitmapSource bitmap)
    {
        var source = new FormatConvertedBitmap(bitmap, PixelFormats.Bgr24, null, 0);
        int stride = (source.PixelWidth * 3 + 3) & ~3;
        int length = checked(stride * source.PixelHeight);
        using (var stream = new MemoryStream(40 + length))
        using (var writer = new BinaryWriter(stream))
        {
            writer.Write(40);
            writer.Write(source.PixelWidth);
            writer.Write(source.PixelHeight);
            writer.Write((short)1);
            writer.Write((short)24);
            writer.Write(0);
            writer.Write(length);
            for (int field = 0; field < 4; field++) writer.Write(0);
            stream.SetLength(40 + length);
            byte[] buffer = stream.GetBuffer();
            source.CopyPixels(buffer, stride, 40);
            var row = new byte[stride];
            for (int y = 0; y < source.PixelHeight / 2; y++)
            {
                int top = 40 + y * stride;
                int bottom = 40 + (source.PixelHeight - 1 - y) * stride;
                Buffer.BlockCopy(buffer, top, row, 0, stride);
                Buffer.BlockCopy(buffer, bottom, buffer, top, stride);
                Buffer.BlockCopy(row, 0, buffer, bottom, stride);
            }
            return stream.ToArray();
        }
    }

    public static void Copy(IntPtr owner, byte[] png, byte[] dib)
    {
        IntPtr dibMemory = Allocate(dib);
        IntPtr pngMemory = IntPtr.Zero;
        try
        {
            uint pngFormat = RegisterClipboardFormat("PNG");
            if (pngFormat != 0) pngMemory = Allocate(png);
            for (int attempt = 0; !OpenClipboard(owner); attempt++)
            {
                if (attempt == 5) throw new Win32Exception();
                Thread.Sleep(45);
            }
            try
            {
                if (!EmptyClipboard() || SetClipboardData(DibFormat, dibMemory) == IntPtr.Zero)
                    throw new Win32Exception();
                dibMemory = IntPtr.Zero;
                if (pngMemory != IntPtr.Zero && SetClipboardData(pngFormat, pngMemory) != IntPtr.Zero)
                    pngMemory = IntPtr.Zero;
            }
            finally { CloseClipboard(); }
        }
        finally
        {
            if (dibMemory != IntPtr.Zero) GlobalFree(dibMemory);
            if (pngMemory != IntPtr.Zero) GlobalFree(pngMemory);
        }
    }

    private static IntPtr Allocate(byte[] bytes)
    {
        var memory = GlobalAlloc(Moveable, new UIntPtr((uint)bytes.Length));
        if (memory == IntPtr.Zero) throw new Win32Exception();
        var pointer = GlobalLock(memory);
        if (pointer == IntPtr.Zero)
        {
            var error = new Win32Exception();
            GlobalFree(memory);
            throw error;
        }
        try { Marshal.Copy(bytes, 0, pointer, bytes.Length); }
        finally { GlobalUnlock(memory); }
        return memory;
    }
}
