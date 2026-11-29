using System.Buffers.Binary;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Security.Cryptography;
using System.Text;
using HangItOut.Model;
using HangItOut.Native;
using Microsoft.UI.Dispatching;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace HangItOut.Watchers;

/// Hangs what you copy: images, text as a note, and links. Windows tells
/// the app when the clipboard changes, so nothing polls. Each kind is off
/// until chosen, and what is copied is only read once its formats say it is
/// that kind and nothing else.
///
/// Never kept: anything a password manager or another app marks as private
/// or not for clipboard history, a file copied in Explorer, and what Hang It
/// Out copies itself.
internal sealed class ClipboardWatcher : IDisposable
{
    /// Marks clipboard content written by Hang It Out, so copying a photo
    /// off the line does not hang it again.
    public const string SelfFormat = "HangItOut.Self";

    private const int MaxImageBytes = 64 * 1024 * 1024;
    private const long MaxPixels = 80_000_000;
    private const int MaxChars = 100_000;
    private const int MaxRtfBytes = 5_000_000;

    private static readonly uint FormatPng = Win32.RegisterClipboardFormat("PNG");
    private static readonly uint FormatRtf = Win32.RegisterClipboardFormat("Rich Text Format");
    private static readonly uint FormatSelf = Win32.RegisterClipboardFormat(SelfFormat);
    /// Password managers set these to keep copies private.
    private static readonly uint FormatExclude = Win32.RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");
    private static readonly uint FormatViewerIgnore = Win32.RegisterClipboardFormat("Clipboard Viewer Ignore");
    private static readonly uint FormatHistory = Win32.RegisterClipboardFormat("CanIncludeInClipboardHistory");

    private readonly DispatcherQueue _ui;
    private readonly DispatcherQueueTimer _settle;
    private readonly nint _hwnd;
    private bool _listening;
    private uint _lastSequence;
    private byte[]? _lastImageHash;
    private string? _lastText;
    private string? _lastSaved;

    /// A copy was saved and is ready to hang. UI thread.
    public event Action<string>? Saved;

    /// Asked before an image hangs: whether a screenshot of this size just
    /// hung, as when Snipping Tool both saves a file and copies the picture.
    public Func<int, int, bool> JustCaptured { get; set; } = (_, _) => false;

    public ClipboardWatcher(DispatcherQueue ui)
    {
        _ui = ui;
        var window = MessageWindow.Shared;
        _hwnd = window.Handle;
        // Read a moment after the change, not during it: the app that copied
        // may still be adding formats, and holding the clipboard then would
        // make its next copy fail.
        _settle = ui.CreateTimer();
        _settle.Interval = TimeSpan.FromMilliseconds(80);
        _settle.IsRepeating = false;
        _settle.Tick += (_, _) => OnClipboardChanged();
        window.Add((msg, _, _) =>
        {
            if (msg != Win32.WM_CLIPBOARDUPDATE) return null;
            _settle.Stop();
            _settle.Start();
            return 0;
        });
        Update();
    }

    private static bool Enabled =>
        Settings.Current.ClipboardImages || Settings.Current.ClipboardText || Settings.Current.ClipboardLinks;

    /// Listens while any kind is on.
    public void Update()
    {
        if (Enabled == _listening) return;
        _listening = Enabled;
        if (_listening)
        {
            // Whatever is on the clipboard already is old news.
            _lastSequence = Win32.GetClipboardSequenceNumber();
            Win32.AddClipboardFormatListener(_hwnd);
        }
        else
        {
            Win32.RemoveClipboardFormatListener(_hwnd);
        }
    }

    private record Copied(string? Text, byte[]? Rtf, byte[]? Png, byte[]? Dib);

    private void OnClipboardChanged()
    {
        var sequence = Win32.GetClipboardSequenceNumber();
        if (sequence == _lastSequence || !Enabled) return;
        _lastSequence = sequence;
        if (Read() is not { } copied) return;

        if (copied.Text is { } text)
        {
            var trimmed = text.Trim();
            if (Note.WebAddress(trimmed) is not null)
            {
                if (Settings.Current.ClipboardLinks) SaveText(trimmed, null, link: true);
            }
            else if (Settings.Current.ClipboardText)
            {
                SaveText(text, copied.Rtf, link: false);
            }
        }
        else if (Settings.Current.ClipboardImages && (copied.Png ?? copied.Dib) is not null)
        {
            _ = SaveImageAsync(copied, sequence);
        }
    }

    /// Reads what was copied, or null when it is not for the line.
    private Copied? Read()
    {
        // Another app may still hold the clipboard; it is not worth a wait.
        if (!Win32.OpenClipboard(_hwnd)) return null;
        try
        {
            if (Win32.IsClipboardFormatAvailable(FormatSelf) || Win32.IsClipboardFormatAvailable(FormatExclude) ||
                Win32.IsClipboardFormatAvailable(FormatViewerIgnore) || Win32.IsClipboardFormatAvailable(Win32.CF_HDROP))
                return null;
            if (Win32.IsClipboardFormatAvailable(FormatHistory) &&
                Win32.ClipboardBytes(FormatHistory, 16) is { Length: >= 4 } flag && BitConverter.ToInt32(flag) == 0)
                return null;

            var hasImage = Win32.IsClipboardFormatAvailable(FormatPng) || Win32.IsClipboardFormatAvailable(Win32.CF_DIBV5) ||
                           Win32.IsClipboardFormatAvailable(Win32.CF_DIB) || Win32.IsClipboardFormatAvailable(Win32.CF_BITMAP);
            var hasText = Win32.IsClipboardFormatAvailable(Win32.CF_UNICODETEXT);

            // Text on its own. A copy that also carries a picture, such as
            // cells from a spreadsheet, is never text: it is up to the
            // images switch, and an image that comes with text is not a
            // picture someone copied either.
            if (hasText && !hasImage)
            {
                if (!Settings.Current.ClipboardText && !Settings.Current.ClipboardLinks) return null;
                if (Win32.ClipboardBytes(Win32.CF_UNICODETEXT, MaxChars * 2 + 2) is not { } bytes) return null;
                var text = Encoding.Unicode.GetString(bytes).TrimEnd('\0');
                if (text.Trim().Length == 0) return null;
                var rtf = Win32.IsClipboardFormatAvailable(FormatRtf) ? Win32.ClipboardBytes(FormatRtf, MaxRtfBytes) : null;
                return new Copied(text, rtf is null ? null : TrimNull(rtf), null, null);
            }
            if (hasImage && !hasText && Settings.Current.ClipboardImages)
            {
                var png = Win32.IsClipboardFormatAvailable(FormatPng) ? Win32.ClipboardBytes(FormatPng, MaxImageBytes) : null;
                var dib = png is null
                    ? Win32.ClipboardBytes(Win32.CF_DIBV5, MaxImageBytes) ?? Win32.ClipboardBytes(Win32.CF_DIB, MaxImageBytes)
                    : null;
                return new Copied(null, null, png, dib);
            }
            return null;
        }
        finally
        {
            Win32.CloseClipboard();
        }
    }

    private static byte[] TrimNull(byte[] bytes)
    {
        var end = Array.IndexOf(bytes, (byte)0);
        return end < 0 ? bytes : bytes[..end];
    }

    /// Notes and links go to their own folder, apart from the captures.
    private void SaveText(string text, byte[]? rtf, bool link)
    {
        if (_lastText == text && _lastSaved is not null && File.Exists(_lastSaved)) return;
        try
        {
            Directory.CreateDirectory(AppPaths.Notes);
            var path = AppPaths.Unique(AppPaths.Notes, link ? "Link" : "Text", rtf is null ? ".txt" : ".rtf");
            if (rtf is null) File.WriteAllText(path, text, new UTF8Encoding(false));
            else File.WriteAllBytes(path, rtf);
            _lastText = text;
            _lastSaved = path;
            Saved?.Invoke(path);
        }
        catch (Exception e)
        {
            Log.Write($"Could not save copied text: {e.Message}");
        }
    }

    private async Task SaveImageAsync(Copied copied, uint sequence)
    {
        try
        {
            var (png, width, height) = await ToPngAsync(copied);
            if (png is null) return;

            // Snipping Tool and Win+PrtScn copy what they also save: give the
            // file a moment to land, and let it hang instead.
            await Task.Delay(1200);
            // Copied over again in the meantime: that copy is the one that counts.
            if (_lastSequence != sequence) return;
            if (JustCaptured(width, height)) return;

            var hash = SHA256.HashData(png);
            if (_lastImageHash is not null && hash.AsSpan().SequenceEqual(_lastImageHash) &&
                _lastSaved is not null && File.Exists(_lastSaved)) return;

            Directory.CreateDirectory(AppPaths.Inbox);
            var path = AppPaths.Unique(AppPaths.Inbox, "Clipboard", ".png");
            await File.WriteAllBytesAsync(path, png);
            _lastImageHash = hash;
            _lastSaved = path;
            _ui.TryEnqueue(() => Saved?.Invoke(path));
        }
        catch (Exception e)
        {
            Log.Write($"Could not save a copied image: {e.Message}");
        }
    }

    /// PNG bytes are kept as they are; a device-independent bitmap becomes
    /// PNG. Either way the image must decode and have a sane size.
    private static async Task<(byte[]? Png, int Width, int Height)> ToPngAsync(Copied copied)
    {
        var source = copied.Png ?? BitmapFile(copied.Dib!);
        using var input = new InMemoryRandomAccessStream();
        await input.WriteAsync(source.AsBuffer());
        input.Seek(0);
        var decoder = await BitmapDecoder.CreateAsync(input);
        int width = (int)decoder.PixelWidth, height = (int)decoder.PixelHeight;
        if (width <= 0 || height <= 0 || (long)width * height > MaxPixels) return (null, 0, 0);
        if (copied.Png is not null) return (copied.Png, width, height);

        using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore);
        using var output = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, output);
        encoder.SetSoftwareBitmap(bitmap);
        await encoder.FlushAsync();
        var bytes = new byte[output.Size];
        output.Seek(0);
        await output.ReadAsync(bytes.AsBuffer(), (uint)bytes.Length, InputStreamOptions.None);
        return (bytes, width, height);
    }

    /// A clipboard bitmap is a BMP file without its 14-byte file header.
    private static byte[] BitmapFile(byte[] dib)
    {
        var headerSize = BinaryPrimitives.ReadInt32LittleEndian(dib);
        var bitCount = BinaryPrimitives.ReadUInt16LittleEndian(dib.AsSpan(14));
        var compression = BinaryPrimitives.ReadInt32LittleEndian(dib.AsSpan(16));
        var colorsUsed = BinaryPrimitives.ReadInt32LittleEndian(dib.AsSpan(32));
        var colors = colorsUsed != 0 ? colorsUsed : bitCount <= 8 ? 1 << bitCount : 0;
        var masks = headerSize == 40 && compression == 3 /* BI_BITFIELDS */ ? 12 : 0;
        var offset = 14 + headerSize + masks + colors * 4;

        var file = new byte[14 + dib.Length];
        file[0] = (byte)'B';
        file[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(2), file.Length);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(10), offset);
        dib.CopyTo(file, 14);
        return file;
    }

    public void Dispose()
    {
        if (_listening) Win32.RemoveClipboardFormatListener(_hwnd);
        _listening = false;
    }
}
