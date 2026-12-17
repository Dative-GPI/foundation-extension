using System;
using System.Linq;
using System.Threading.Tasks;

using SkiaSharp;

using Microsoft.Extensions.Logging;

using Foundation.Extension.Context.Abstractions;

namespace Foundation.Extension.Context.Services
{
    public class ImageHelper : IImageHelper
    {
        private const int THUMBNAIL_SIZE = 90;

        // Formats acceptés en entrée. Les autres (TIFF, BMP, ICO, HEIF...) sont refusés
        // pour limiter les décodeurs exposés aux octets envoyés par les utilisateurs.
        private static readonly SKEncodedImageFormat[] ALLOWED_FORMATS = new[]
        {
            SKEncodedImageFormat.Jpeg,
            SKEncodedImageFormat.Png,
            SKEncodedImageFormat.Webp,
            SKEncodedImageFormat.Gif
        };

        // Garde-fou contre les bombes de décompression : quelques Ko de PNG peuvent annoncer des milliards de pixels.
        private const long MAX_PIXELS = 50_000_000;

        private ILogger<ImageHelper> _logger;

        public ImageHelper(ILogger<ImageHelper> logger)
        {
            _logger = logger;
        }

        public Task<Models.Image> Compute(byte[] data, int maxSize)
        {
            using var encoded = SKData.CreateCopy(data);
            using var codec = SKCodec.Create(encoded);
            if (codec == null || !ALLOWED_FORMATS.Contains(codec.EncodedFormat))
            {
                throw new NotSupportedException("Format d'image non supporté (attendu : JPEG, PNG, WebP ou GIF)");
            }
            if ((long)codec.Info.Width * codec.Info.Height > MAX_PIXELS)
            {
                throw new NotSupportedException($"Image trop grande ({codec.Info.Width}x{codec.Info.Height})");
            }

            // Décodage de la première image (un GIF animé n'est pas conservé animé)
            using var source = SKBitmap.Decode(codec, codec.Info.WithColorType(SKColorType.Rgba8888).WithAlphaType(SKAlphaType.Unpremul));

            using var thumbnail = Resize(source, THUMBNAIL_SIZE);
            using var raw = Resize(source, maxSize);

            // BlurHash 4x3 calculé sur l'image redimensionnée (pixels RGBA non prémultipliés, alpha ignoré)
            var blurHash = BlurHashEncoder.Encode(raw.GetPixelSpan(), raw.Width, raw.Height, 4, 3);

            using var rawPng = raw.Encode(SKEncodedImageFormat.Png, 100);
            using var thumbnailPng = thumbnail.Encode(SKEncodedImageFormat.Png, 100);

            var result = new Models.Image()
            {
                BlurHash = blurHash,
                Data = rawPng.ToArray(),
                Thumbnail = thumbnailPng.ToArray(),
                Width = source.Width,
                Height = source.Height
            };

            return Task.FromResult(result);
        }

        /// <summary>
        /// Réduit l'image pour que son plus petit côté mesure <paramref name="size"/> pixels, en gardant le ratio.
        /// Jamais d'agrandissement : si un côté est déjà plus petit que <paramref name="size"/>, l'image est copiée telle quelle.
        /// </summary>
        private static SKBitmap Resize(SKBitmap source, int size)
        {
            if (source.Width < size || source.Height < size)
            {
                var copy = new SKBitmap(source.Info);
                source.GetPixelSpan().CopyTo(copy.GetPixelSpan());
                return copy;
            }

            var ratio = (float)source.Height / source.Width;
            int width;
            int height;
            if (source.Width <= source.Height)
            {
                width = size;
                height = (int)MathF.Round(size * ratio);
            }
            else
            {
                height = size;
                width = (int)MathF.Round(size / ratio);
            }

            // Filtrage linéaire avec mipmaps : pas de crénelage même pour une forte réduction (ex. 4000 px vers 90 px)
            var resized = source.Resize(source.Info.WithSize(width, height), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
            return resized;
        }
    }
}
