using System;
using System.Text;

namespace Foundation.Extension.Context.Services
{
    /// <summary>
    /// Encodeur BlurHash (https://github.com/woltapp/blurhash, algorithme sous licence MIT).
    /// Travaille sur des pixels RGBA 8 bits ; l'alpha est ignoré.
    /// </summary>
    public static class BlurHashEncoder
    {
        private const string Base83Characters = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz#$%*+,-.:;=?@[]^_{|}~";

        public static string Encode(ReadOnlySpan<byte> rgba, int width, int height, int componentsX, int componentsY)
        {
            if (componentsX < 1 || componentsX > 9 || componentsY < 1 || componentsY > 9)
            {
                throw new ArgumentOutOfRangeException(nameof(componentsX), "BlurHash accepte de 1 à 9 composantes par axe");
            }
            if (rgba.Length != width * height * 4)
            {
                throw new ArgumentException("Le tampon doit contenir width * height pixels RGBA", nameof(rgba));
            }

            // Pixels convertis une fois en lumière linéaire (sRGB -> linéaire), un tableau par canal
            var pixelCount = width * height;
            var red = new double[pixelCount];
            var green = new double[pixelCount];
            var blue = new double[pixelCount];
            for (var index = 0; index < pixelCount; index++)
            {
                red[index] = SrgbToLinear(rgba[index * 4]);
                green[index] = SrgbToLinear(rgba[index * 4 + 1]);
                blue[index] = SrgbToLinear(rgba[index * 4 + 2]);
            }

            // Facteurs de la transformée en cosinus : composante (0,0) = couleur moyenne, les autres = variations
            var factors = new double[componentsX * componentsY, 3];
            for (var componentY = 0; componentY < componentsY; componentY++)
            {
                for (var componentX = 0; componentX < componentsX; componentX++)
                {
                    var normalisation = componentX == 0 && componentY == 0 ? 1.0 : 2.0;
                    double sumRed = 0, sumGreen = 0, sumBlue = 0;
                    for (var y = 0; y < height; y++)
                    {
                        var basisY = Math.Cos(Math.PI * componentY * y / height);
                        for (var x = 0; x < width; x++)
                        {
                            var basis = normalisation * Math.Cos(Math.PI * componentX * x / width) * basisY;
                            var index = y * width + x;
                            sumRed += basis * red[index];
                            sumGreen += basis * green[index];
                            sumBlue += basis * blue[index];
                        }
                    }
                    var factorIndex = componentY * componentsX + componentX;
                    factors[factorIndex, 0] = sumRed / pixelCount;
                    factors[factorIndex, 1] = sumGreen / pixelCount;
                    factors[factorIndex, 2] = sumBlue / pixelCount;
                }
            }

            var hash = new StringBuilder();
            AppendBase83(hash, componentsX - 1 + (componentsY - 1) * 9, 1);

            // Amplitude maximale des composantes AC, quantifiée sur un caractère
            var factorCount = componentsX * componentsY;
            double maximumValue;
            if (factorCount > 1)
            {
                double actualMaximum = 0;
                for (var factorIndex = 1; factorIndex < factorCount; factorIndex++)
                {
                    for (var channel = 0; channel < 3; channel++)
                    {
                        actualMaximum = Math.Max(actualMaximum, Math.Abs(factors[factorIndex, channel]));
                    }
                }
                var quantisedMaximum = (int)Math.Max(0, Math.Min(82, Math.Floor(actualMaximum * 166 - 0.5)));
                maximumValue = (quantisedMaximum + 1) / 166.0;
                AppendBase83(hash, quantisedMaximum, 1);
            }
            else
            {
                maximumValue = 1;
                AppendBase83(hash, 0, 1);
            }

            // Composante DC : couleur moyenne en sRGB sur 4 caractères
            var dc = (LinearToSrgb(factors[0, 0]) << 16) + (LinearToSrgb(factors[0, 1]) << 8) + LinearToSrgb(factors[0, 2]);
            AppendBase83(hash, dc, 4);

            // Composantes AC : 19 niveaux par canal, 2 caractères chacune
            for (var factorIndex = 1; factorIndex < factorCount; factorIndex++)
            {
                var quantisedRed = QuantiseAc(factors[factorIndex, 0], maximumValue);
                var quantisedGreen = QuantiseAc(factors[factorIndex, 1], maximumValue);
                var quantisedBlue = QuantiseAc(factors[factorIndex, 2], maximumValue);
                AppendBase83(hash, quantisedRed * 19 * 19 + quantisedGreen * 19 + quantisedBlue, 2);
            }

            var result = hash.ToString();
            return result;
        }

        private static double SrgbToLinear(byte value)
        {
            var normalised = value / 255.0;
            var result = normalised <= 0.04045
                ? normalised / 12.92
                : Math.Pow((normalised + 0.055) / 1.055, 2.4);
            return result;
        }

        private static int LinearToSrgb(double value)
        {
            var clamped = Math.Clamp(value, 0, 1);
            var result = clamped <= 0.0031308
                ? (int)(clamped * 12.92 * 255 + 0.5)
                : (int)((1.055 * Math.Pow(clamped, 1 / 2.4) - 0.055) * 255 + 0.5);
            return result;
        }

        private static int QuantiseAc(double value, double maximumValue)
        {
            var normalised = value / maximumValue;
            var signedRoot = Math.Sign(normalised) * Math.Sqrt(Math.Abs(normalised));
            var result = (int)Math.Max(0, Math.Min(18, Math.Floor(signedRoot * 9 + 9.5)));
            return result;
        }

        private static void AppendBase83(StringBuilder hash, int value, int length)
        {
            for (var position = 1; position <= length; position++)
            {
                var digit = value / (int)Math.Pow(83, length - position) % 83;
                hash.Append(Base83Characters[digit]);
            }
        }
    }
}
