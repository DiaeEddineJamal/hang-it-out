using HangItOut.Shell;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;

namespace HangItOut.Model;

/// Reads an image just large enough for its card: twice the card's size, as
/// on a high-DPI screen, and no more, since every photo on the line keeps
/// one in memory.
internal static class Thumbnails
{
    public static async Task<Pegged?> LoadAsync(string path)
    {
        // A capture can still be being written when it is noticed.
        for (var attempt = 0; attempt < 12; attempt++)
        {
            try
            {
                using var file = new FileStream(path, FileMode.Open, FileAccess.Read,
                                                FileShare.ReadWrite | FileShare.Delete);
                using var stream = file.AsRandomAccessStream();
                var decoder = await BitmapDecoder.CreateAsync(stream);
                int width = (int)decoder.OrientedPixelWidth, height = (int)decoder.OrientedPixelHeight;

                var (photoWidth, _) = Layout.PhotoSize(width, height);
                var bitmap = new BitmapImage
                {
                    DecodePixelType = DecodePixelType.Physical,
                    DecodePixelWidth = Math.Min(width, (int)Math.Ceiling(photoWidth * 2 * 1.035)),
                };
                stream.Seek(0);
                await bitmap.SetSourceAsync(stream);

                return new Pegged { Path = path, PixelWidth = width, PixelHeight = height, Thumb = bitmap };
            }
            catch (FileNotFoundException)
            {
                return null;
            }
            catch (Exception)
            {
                await Task.Delay(250);
            }
        }
        return null;
    }
}
