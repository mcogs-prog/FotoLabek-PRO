using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FotoLabek.Helpers
{
    public class ExifSummary
    {
        public string CameraModel { get; set; } = "Brak danych EXIF";
        public string LensInfo { get; set; } = "-";
        public string ExposureSettings { get; set; } = "-";
        public string DateTaken { get; set; } = "-";
        public string Megapixels { get; set; } = "-";
    }

    public class RgbHistogramData
    {
        public int[] R { get; } = new int[256];
        public int[] G { get; } = new int[256];
        public int[] B { get; } = new int[256];
        public int MaxCount { get; set; } = 1;
    }

    public class AutoAnalysisResult
    {
        public double SuggestedExposure { get; set; }
        public double SuggestedContrast { get; set; }
        public double SuggestedHighlights { get; set; }
        public double SuggestedShadows { get; set; }
        public double SuggestedTemp { get; set; }
        public double SuggestedTint { get; set; }
        public double SuggestedVibrance { get; set; }
    }

    public class SpotHealPoint
    {
        public double NormX { get; set; }
        public double NormY { get; set; }
        public double RadiusNorm { get; set; } = 0.015;
    }

    public class EditParameters
    {
        public double Exposure { get; set; } = 0.0;
        public double Contrast { get; set; } = 0.0;
        public double Highlights { get; set; } = 0.0;
        public double Shadows { get; set; } = 0.0;
        public double Blacks { get; set; } = 0.0;

        public double Temperature { get; set; } = 0.0;
        public double Tint { get; set; } = 0.0;
        public double Vibrance { get; set; } = 0.0;
        public double Saturation { get; set; } = 0.0;

        public double SkinWarmth { get; set; } = 0.0;
        public double FoliageSat { get; set; } = 0.0;
        public double SkyBlueSat { get; set; } = 0.0;

        // Krzywe tonalne
        public double CurveShadows { get; set; } = 0.0;
        public double CurveMidtones { get; set; } = 0.0;
        public double CurveHighlights { get; set; } = 0.0;

        // Filtry kreatywne i Color Grading
        public double SepiaTone { get; set; } = 0.0;
        public double TealOrange { get; set; } = 0.0;
        public double CrossProcess { get; set; } = 0.0;
        public double FilmGrain { get; set; } = 0.0;
        public double MorningGlow { get; set; } = 0.0;
        public double Dehaze { get; set; } = 0.0;
        public string LutFilePath { get; set; } = string.Empty;
        public double LutStrength { get; set; } = 100.0;
        [JsonIgnore]
        public CubeLut3D? ActiveLut { get; set; } = null;
        public List<SpotHealPoint> HealSpots { get; set; } = new();
        public double NoiseReduction { get; set; } = 0.0;
        public double SplitShadowHue { get; set; } = 210.0;
        public double SplitHighHue { get; set; } = 40.0;
        public double SplitStrength { get; set; } = 0.0;

        // Filtry lokalne v3.0: Gradient połówkowy (ND) & Radialny (Spotlight)
        public double GradExposure { get; set; } = 0.0;     // -2.0 .. +2.0 EV
        public double GradTemp { get; set; } = 0.0;         // -50 .. +50
        public double GradPosition { get; set; } = 0.45;    // 0.1 .. 0.9
        public double GradFeather { get; set; } = 0.25;     // 0.05 .. 0.50

        public double RadialExposure { get; set; } = 0.0;   // -2.0 .. +2.0 EV (tło/zewnątrz)
        public double RadialRadius { get; set; } = 0.55;    // 0.15 .. 0.90
        public double RadialFeather { get; set; } = 0.35;   // 0.10 .. 0.80

        // Geometria i Optyka
        public double Clarity { get; set; } = 0.0;
        public double Sharpen { get; set; } = 0.0;
        public double Vignette { get; set; } = 0.0;
        public double StraightenAngle { get; set; } = 0.0;
        public double PerspectiveVertical { get; set; } = 0.0;
        public int Rotation { get; set; } = 0;
        public bool FlipHorizontal { get; set; } = false;
        public bool FlipVertical { get; set; } = false;

        public bool IsCropped { get; set; } = false;
        public Rect CropRectNorm { get; set; } = new Rect(0, 0, 1, 1);

        // Ramka i Passe-partout
        public bool EnableFrame { get; set; } = false;
        public double FrameWidthPercent { get; set; } = 3.0;
        public int FrameColorIndex { get; set; } = 0;

        // Znak wodny (Tekst lub Logo PNG)
        public bool EnableWatermark { get; set; } = false;
        public string WatermarkText { get; set; } = "© OGŚ Photography";
        public string WatermarkLogoPath { get; set; } = string.Empty;
        public double WatermarkOpacity { get; set; } = 0.65;
        public int WatermarkPosition { get; set; } = 0;

        // Podgląd (niezapisywane do eksportu)
        public bool IsSplitCompare { get; set; } = false;
        public double SplitPosition { get; set; } = 0.5;
        public bool ShowClipping { get; set; } = false;

        public EditParameters Clone()
        {
            var copy = (EditParameters)MemberwiseClone();
            copy.HealSpots = new List<SpotHealPoint>();
            if (HealSpots != null)
            {
                foreach (var sp in HealSpots)
                    copy.HealSpots.Add(new SpotHealPoint { NormX = sp.NormX, NormY = sp.NormY, RadiusNorm = sp.RadiusNorm });
            }
            return copy;
        }

        public bool HasAnyModification()
        {
            return Math.Abs(Exposure) > 0.01 || Math.Abs(Contrast) > 0.1 || Math.Abs(Highlights) > 0.1
                || Math.Abs(Shadows) > 0.1 || Math.Abs(Blacks) > 0.1 || Math.Abs(Temperature) > 0.1
                || Math.Abs(Tint) > 0.1 || Math.Abs(Vibrance) > 0.1 || Math.Abs(Saturation) > 0.1
                || Math.Abs(SkinWarmth) > 0.1 || Math.Abs(FoliageSat) > 0.1 || Math.Abs(SkyBlueSat) > 0.1
                || Math.Abs(CurveShadows) > 0.1 || Math.Abs(CurveMidtones) > 0.1 || Math.Abs(CurveHighlights) > 0.1
                || Math.Abs(SepiaTone) > 0.1 || Math.Abs(TealOrange) > 0.1 || Math.Abs(CrossProcess) > 0.1
                || Math.Abs(FilmGrain) > 0.1 || Math.Abs(MorningGlow) > 0.1 || Math.Abs(NoiseReduction) > 0.1
                || Math.Abs(SplitStrength) > 0.1 || Math.Abs(GradExposure) > 0.01 || Math.Abs(GradTemp) > 0.1
                || Math.Abs(RadialExposure) > 0.01 || Math.Abs(Clarity) > 0.1 || Math.Abs(Sharpen) > 0.1
                || Math.Abs(Vignette) > 0.1 || Math.Abs(StraightenAngle) > 0.05 || Math.Abs(PerspectiveVertical) > 0.1
                || Rotation != 0 || FlipHorizontal || FlipVertical || IsCropped || Math.Abs(Dehaze) > 0.1 || !string.IsNullOrEmpty(LutFilePath) || (HealSpots != null && HealSpots.Count > 0) || EnableFrame || EnableWatermark;
        }
    }

    public static class ImageProcessor
    {
        public static ExifSummary ReadExifMetadata(string filePath, int width, int height)
        {
            var info = new ExifSummary
            {
                Megapixels = $"{(width * height) / 1_000_000.0:F1} MP ({width}×{height})"
            };

            try
            {
                using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
                var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
                if (decoder.Frames.Count > 0 && decoder.Frames[0].Metadata is BitmapMetadata meta)
                {
                    string cam = meta.CameraModel ?? string.Empty;
                    string make = meta.CameraManufacturer ?? string.Empty;
                    if (!string.IsNullOrWhiteSpace(cam))
                    {
                        info.CameraModel = cam.StartsWith(make, StringComparison.OrdinalIgnoreCase) ? cam : $"{make} {cam}".Trim();
                    }

                    if (!string.IsNullOrWhiteSpace(meta.DateTaken))
                    {
                        info.DateTaken = meta.DateTaken;
                    }

                    object? isoObj = meta.GetQuery("/app1/ifd/exif/{ushort=34855}");
                    object? fNumObj = meta.GetQuery("/app1/ifd/exif/{ushort=33437}");
                    object? expTimeObj = meta.GetQuery("/app1/ifd/exif/{ushort=33434}");
                    object? focalObj = meta.GetQuery("/app1/ifd/exif/{ushort=37386}");

                    var parts = new List<string>();
                    if (focalObj != null) parts.Add($"{ConvertRational(focalObj):F0}mm");
                    if (fNumObj != null) parts.Add($"f/{ConvertRational(fNumObj):F1}");
                    if (expTimeObj != null)
                    {
                        double sec = ConvertRational(expTimeObj);
                        parts.Add(sec > 0 && sec < 1 ? $"1/{Math.Round(1.0 / sec)}s" : $"{sec:F1}s");
                    }
                    if (isoObj != null) parts.Add($"ISO {isoObj}");

                    if (parts.Count > 0)
                    {
                        info.ExposureSettings = string.Join("  •  ", parts);
                    }
                }
            }
            catch { }

            return info;
        }

        private static double ConvertRational(object val)
        {
            try
            {
                if (val is ulong u)
                {
                    uint num = (uint)(u & 0xFFFFFFFF);
                    uint den = (uint)(u >> 32);
                    return den != 0 ? (double)num / den : num;
                }
                return Convert.ToDouble(val);
            }
            catch { return 0; }
        }

        /// <summary>
        /// Pipeta balansu bieli – próbkuje obszar 5x5 wokół klikniętego punktu i wylicza korektę Temp/Tint.
        /// </summary>
        public static (double Temp, double Tint) CalculateWhiteBalanceFromPoint(BitmapSource source, double normX, double normY)
        {
            FormatConvertedBitmap formatted = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
            int w = formatted.PixelWidth;
            int h = formatted.PixelHeight;
            int cx = Math.Clamp((int)(normX * w), 2, Math.Max(2, w - 3));
            int cy = Math.Clamp((int)(normY * h), 2, Math.Max(2, h - 3));

            int rx = Math.Max(0, cx - 2);
            int ry = Math.Max(0, cy - 2);
            int rw = Math.Min(5, w - rx);
            int rh = Math.Min(5, h - ry);

            byte[] patch = new byte[rw * rh * 4];
            formatted.CopyPixels(new Int32Rect(rx, ry, rw, rh), patch, rw * 4, 0);

            double sumR = 0, sumG = 0, sumB = 0;
            int count = rw * rh;
            for (int i = 0; i < patch.Length; i += 4)
            {
                sumB += patch[i];
                sumG += patch[i + 1];
                sumR += patch[i + 2];
            }

            double avgR = (sumR / count) / 255.0;
            double avgG = (sumG / count) / 255.0;
            double avgB = (sumB / count) / 255.0;

            // W ApplyAdjustments: r += temp*0.16/100; b -= temp*0.16/100; => chcemy avgR + d = avgB - d => d = (avgB - avgR)/2
            double temp = ((avgB - avgR) / 2.0) / 0.0016;
            double targetGray = (avgR + avgB) / 2.0;
            double tint = (targetGray - avgG) / 0.0016;

            return (Math.Round(Math.Clamp(temp, -50, 50)), Math.Round(Math.Clamp(tint, -50, 50)));
        }

        public static RgbHistogramData CalculateHistogram(BitmapSource source)
        {
            var data = new RgbHistogramData();
            try
            {
                FormatConvertedBitmap formatted = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
                int w = formatted.PixelWidth;
                int h = formatted.PixelHeight;
                int stride = w * 4;
                byte[] pixels = new byte[h * stride];
                formatted.CopyPixels(pixels, stride, 0);

                int step = Math.Max(1, (w * h) / 40000);
                for (int i = 0; i < pixels.Length - 4; i += 4 * step)
                {
                    data.B[pixels[i]]++;
                    data.G[pixels[i + 1]]++;
                    data.R[pixels[i + 2]]++;
                }

                int max = 1;
                for (int i = 2; i < 254; i++)
                {
                    if (data.R[i] > max) max = data.R[i];
                    if (data.G[i] > max) max = data.G[i];
                    if (data.B[i] > max) max = data.B[i];
                }
                data.MaxCount = max;
            }
            catch { }
            return data;
        }

        public static AutoAnalysisResult AnalyzeImageForAuto(BitmapSource source)
        {
            FormatConvertedBitmap formatted = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
            int width = formatted.PixelWidth;
            int height = formatted.PixelHeight;
            int stride = width * 4;
            byte[] pixels = new byte[height * stride];
            formatted.CopyPixels(pixels, stride, 0);

            long sumR = 0, sumG = 0, sumB = 0;
            double sumLum = 0;
            int darkPixels = 0;
            int brightPixels = 0;
            int step = Math.Max(1, (width * height) / 25000);

            int count = 0;
            for (int idx = 0; idx < pixels.Length - 4; idx += 4 * step)
            {
                byte b = pixels[idx];
                byte g = pixels[idx + 1];
                byte r = pixels[idx + 2];

                sumR += r;
                sumG += g;
                sumB += b;

                double lum = (0.299 * r + 0.587 * g + 0.114 * b) / 255.0;
                sumLum += lum;
                if (lum < 0.2) darkPixels++;
                if (lum > 0.85) brightPixels++;
                count++;
            }

            if (count == 0) return new AutoAnalysisResult();

            double avgLum = sumLum / count;
            double avgR = (double)sumR / count;
            double avgG = (double)sumG / count;
            double avgB = (double)sumB / count;

            var res = new AutoAnalysisResult();

            double expDiff = (0.48 - avgLum) * 2.4;
            res.SuggestedExposure = Math.Round(Math.Clamp(expDiff, -1.2, 1.4), 1);

            double darkRatio = (double)darkPixels / count;
            double brightRatio = (double)brightPixels / count;
            res.SuggestedShadows = darkRatio > 0.25 ? Math.Min(75, Math.Round(darkRatio * 140)) : 20;
            res.SuggestedHighlights = brightRatio > 0.15 ? -Math.Min(80, Math.Round(brightRatio * 200)) : -25;

            double wbDiffTemp = (avgB - avgR) * 0.25;
            res.SuggestedTemp = Math.Round(Math.Clamp(wbDiffTemp, -25, 25));

            double wbDiffTint = ((avgR + avgB) / 2.0 - avgG) * 0.20;
            res.SuggestedTint = Math.Round(Math.Clamp(wbDiffTint, -15, 15));

            res.SuggestedContrast = 18;
            res.SuggestedVibrance = 22;

            return res;
        }

        public static BitmapSource ApplyAdjustments(BitmapSource source, EditParameters p)
        {
            BitmapSource workingSource = source;

            if (p.IsCropped && p.CropRectNorm.Width > 0.05 && p.CropRectNorm.Height > 0.05)
            {
                int cropX = Math.Clamp((int)(source.PixelWidth * p.CropRectNorm.X), 0, source.PixelWidth - 1);
                int cropY = Math.Clamp((int)(source.PixelHeight * p.CropRectNorm.Y), 0, source.PixelHeight - 1);
                int cropW = Math.Clamp((int)(source.PixelWidth * p.CropRectNorm.Width), 1, source.PixelWidth - cropX);
                int cropH = Math.Clamp((int)(source.PixelHeight * p.CropRectNorm.Height), 1, source.PixelHeight - cropY);

                CroppedBitmap cropped = new CroppedBitmap(source, new Int32Rect(cropX, cropY, cropW, cropH));
                cropped.Freeze();
                workingSource = cropped;
            }

            FormatConvertedBitmap formatted = new FormatConvertedBitmap();
            formatted.BeginInit();
            formatted.Source = workingSource;
            formatted.DestinationFormat = PixelFormats.Bgra32;
            formatted.EndInit();
            formatted.Freeze();

            int width = formatted.PixelWidth;
            int height = formatted.PixelHeight;
            int stride = width * 4;
            byte[] srcPixels = new byte[height * stride];
            formatted.CopyPixels(srcPixels, stride, 0);

            byte[] dstPixels = new byte[srcPixels.Length];

            double expFactor = Math.Pow(2.0, p.Exposure);
            double contrastFactor = (100.0 + p.Contrast) / 100.0;
            contrastFactor *= contrastFactor;

            double satFactor = (100.0 + p.Saturation) / 100.0;
            if (p.Saturation <= -100.0) satFactor = 0.0;

            double vibFactor = p.Vibrance / 100.0;
            double tempFactor = p.Temperature / 100.0;
            double tintFactor = p.Tint / 100.0;

            double highFactor = p.Highlights / 100.0;
            double shadowFactor = p.Shadows / 100.0;
            double blackFactor = p.Blacks / 100.0;

            double skinFactor = p.SkinWarmth / 100.0;
            double foliageFactor = p.FoliageSat / 100.0;
            double skyFactor = p.SkyBlueSat / 100.0;

            double cShadow = p.CurveShadows / 100.0;
            double cMid = p.CurveMidtones / 100.0;
            double cHigh = p.CurveHighlights / 100.0;

            double sepiaFactor = p.SepiaTone / 100.0;
            double tealOrangeFactor = p.TealOrange / 100.0;
            double crossFactor = p.CrossProcess / 100.0;
            double grainFactor = (p.FilmGrain / 100.0) * 0.14;
            double glowFactor = p.MorningGlow / 100.0;
            double dehazeFactor = p.Dehaze / 100.0;
            CubeLut3D? lutToUse = p.ActiveLut;
            if (lutToUse == null && !string.IsNullOrWhiteSpace(p.LutFilePath) && File.Exists(p.LutFilePath))
            {
                lutToUse = CubeLut3D.LoadFromFile(p.LutFilePath);
            }
            double lutStrength = Math.Clamp(p.LutStrength / 100.0, 0.0, 1.0);

            double splitStr = p.SplitStrength / 100.0;
            double shRad = p.SplitShadowHue * Math.PI / 180.0;
            double hiRad = p.SplitHighHue * Math.PI / 180.0;
            double shR = Math.Cos(shRad), shG = Math.Cos(shRad - 2.094), shB = Math.Cos(shRad + 2.094);
            double hiR = Math.Cos(hiRad), hiG = Math.Cos(hiRad - 2.094), hiB = Math.Cos(hiRad + 2.094);

            // Filtry lokalne
            bool hasGrad = Math.Abs(p.GradExposure) > 0.01 || Math.Abs(p.GradTemp) > 0.5;
            double gradExpVal = p.GradExposure;
            double gradTempVal = p.GradTemp / 100.0;
            double gradPos = Math.Clamp(p.GradPosition, 0.05, 0.95);
            double gradFeather = Math.Max(0.04, p.GradFeather);

            bool hasRadial = Math.Abs(p.RadialExposure) > 0.01;
            double radExpVal = p.RadialExposure;
            double radRadius = Math.Clamp(p.RadialRadius, 0.1, 0.95);
            double radFeather = Math.Max(0.05, p.RadialFeather);

            double centerX = width / 2.0;
            double centerY = height / 2.0;
            double maxDist = Math.Sqrt(centerX * centerX + centerY * centerY);
            double vigStrength = p.Vignette / 50.0;

            int splitPixelX = p.IsSplitCompare ? (int)(width * Math.Clamp(p.SplitPosition, 0.05, 0.95)) : -1;

            Parallel.For(0, height, y =>
            {
                int rowOffset = y * stride;
                double dy = y - centerY;
                double ny = (double)y / height;
                int seed = y * 7919 + 104729;

                // Waga filtra połówkowego (1.0 na górze, 0.0 poniżej strefy przejścia)
                double gradWeight = 0.0;
                if (hasGrad)
                {
                    double startY = gradPos - gradFeather * 0.5;
                    double endY = gradPos + gradFeather * 0.5;
                    if (ny <= startY) gradWeight = 1.0;
                    else if (ny < endY) gradWeight = 1.0 - (ny - startY) / (endY - startY);
                }

                for (int x = 0; x < width; x++)
                {
                    int i = rowOffset + (x * 4);

                    if (p.IsSplitCompare && x < splitPixelX)
                    {
                        dstPixels[i] = srcPixels[i];
                        dstPixels[i + 1] = srcPixels[i + 1];
                        dstPixels[i + 2] = srcPixels[i + 2];
                        dstPixels[i + 3] = srcPixels[i + 3];
                        continue;
                    }

                    if (p.IsSplitCompare && (x == splitPixelX || x == splitPixelX + 1))
                    {
                        dstPixels[i] = 255;
                        dstPixels[i + 1] = 255;
                        dstPixels[i + 2] = 255;
                        dstPixels[i + 3] = 255;
                        continue;
                    }

                    double b = srcPixels[i] / 255.0;
                    double g = srcPixels[i + 1] / 255.0;
                    double r = srcPixels[i + 2] / 255.0;
                    byte a = srcPixels[i + 3];

                    // 1. Ekspozycja globalna + Filtry lokalne (Gradient & Radial)
                    double localExpFactor = expFactor;
                    if (hasGrad && gradWeight > 0.0)
                    {
                        localExpFactor *= Math.Pow(2.0, gradExpVal * gradWeight);
                    }
                    if (hasRadial)
                    {
                        double dxR = (x - centerX) / centerX;
                        double dyR = (y - centerY) / centerY;
                        double distR = Math.Sqrt(dxR * dxR + dyR * dyR);
                        double rStart = Math.Max(0.0, radRadius - radFeather * 0.5);
                        double rEnd = radRadius + radFeather * 0.5;
                        double radWeight = distR <= rStart ? 0.0 : (distR >= rEnd ? 1.0 : (distR - rStart) / (rEnd - rStart));
                        if (radWeight > 0.0)
                        {
                            localExpFactor *= Math.Pow(2.0, radExpVal * radWeight);
                        }
                    }

                    r *= localExpFactor;
                    g *= localExpFactor;
                    b *= localExpFactor;

                    // 2. Balans bieli (+ temperatura filtra połówkowego)
                    double effTemp = tempFactor + (hasGrad ? gradTempVal * gradWeight : 0.0);
                    if (effTemp != 0.0)
                    {
                        r += effTemp * 0.16;
                        b -= effTemp * 0.16;
                    }
                    if (tintFactor != 0.0)
                    {
                        g += tintFactor * 0.16;
                    }

                    // 3. Kontrast i Punkt czerni
                    r = ((r - 0.5) * contrastFactor) + 0.5 + (blackFactor * 0.08);
                    g = ((g - 0.5) * contrastFactor) + 0.5 + (blackFactor * 0.08);
                    b = ((b - 0.5) * contrastFactor) + 0.5 + (blackFactor * 0.08);

                    // 4. Światła i Cienie
                    double lum = 0.299 * r + 0.587 * g + 0.114 * b;
                    if (highFactor != 0.0 && lum > 0.5)
                    {
                        double weight = (lum - 0.5) * 2.0;
                        double adj = highFactor * weight * 0.28;
                        r += adj; g += adj; b += adj;
                    }
                    if (shadowFactor != 0.0 && lum < 0.5)
                    {
                        double weight = (0.5 - lum) * 2.0;
                        double adj = shadowFactor * weight * 0.28;
                        r += adj; g += adj; b += adj;
                    }

                    // 5. Krzywe tonalne
                    lum = 0.299 * r + 0.587 * g + 0.114 * b;
                    if (cShadow != 0.0 && lum < 0.4)
                    {
                        double wShadow = (0.4 - lum) / 0.4;
                        double adj = cShadow * wShadow * 0.25;
                        r += adj; g += adj; b += adj;
                    }
                    if (cMid != 0.0)
                    {
                        double wMid = 1.0 - Math.Abs(lum - 0.5) * 2.0;
                        if (wMid > 0)
                        {
                            double adj = cMid * wMid * 0.22;
                            r += adj; g += adj; b += adj;
                        }
                    }
                    if (cHigh != 0.0 && lum > 0.6)
                    {
                        double wHigh = (lum - 0.6) / 0.4;
                        double adj = cHigh * wHigh * 0.25;
                        r += adj; g += adj; b += adj;
                    }

                    // 6. Filtry kreatywne
                    lum = 0.299 * r + 0.587 * g + 0.114 * b;
                    if (tealOrangeFactor > 0.0)
                    {
                        if (lum < 0.48)
                        {
                            double w = (0.48 - lum) * 2.0 * tealOrangeFactor;
                            r -= w * 0.14;
                            g += w * 0.06;
                            b += w * 0.18;
                        }
                        else
                        {
                            double w = (lum - 0.48) * 2.0 * tealOrangeFactor;
                            r += w * 0.18;
                            g += w * 0.06;
                            b -= w * 0.15;
                        }
                    }

                    if (crossFactor > 0.0)
                    {
                        r += (lum - 0.35) * crossFactor * 0.25;
                        g += (lum - 0.45) * crossFactor * 0.30;
                        b += (0.55 - lum) * crossFactor * 0.30;
                    }

                    if (splitStr > 0.0)
                    {
                        if (lum < 0.5)
                        {
                            double w = (0.5 - lum) * 2.0 * splitStr * 0.16;
                            r += shR * w; g += shG * w; b += shB * w;
                        }
                        else
                        {
                            double w = (lum - 0.5) * 2.0 * splitStr * 0.16;
                            r += hiR * w; g += hiG * w; b += hiB * w;
                        }
                    }

                    // 7. Selektywne HSL
                    if (skinFactor != 0.0 && r > g && g > b)
                    {
                        r += skinFactor * 0.12;
                        g += skinFactor * 0.05;
                    }
                    if (foliageFactor != 0.0 && g > r && g > b)
                    {
                        double gSat = (g - Math.Max(r, b)) * foliageFactor;
                        g += gSat * 0.35;
                    }
                    if (skyFactor != 0.0 && b > r)
                    {
                        double bSat = (b - r) * skyFactor;
                        b += bSat * 0.40;
                        g += bSat * 0.15;
                    }

                    // 8. Nasycenie i Jaskrawość
                    lum = 0.299 * r + 0.587 * g + 0.114 * b;
                    if (satFactor == 0.0)
                    {
                        r = lum; g = lum; b = lum;
                    }
                    else
                    {
                        if (satFactor != 1.0)
                        {
                            r = lum + (r - lum) * satFactor;
                            g = lum + (g - lum) * satFactor;
                            b = lum + (b - lum) * satFactor;
                        }

                        if (vibFactor != 0.0)
                        {
                            double maxC = Math.Max(r, Math.Max(g, b));
                            double minC = Math.Min(r, Math.Min(g, b));
                            double currentSat = maxC > 0 ? (maxC - minC) / maxC : 0;
                            double weight = (1.0 - currentSat) * vibFactor;
                            r += (r - lum) * weight;
                            g += (g - lum) * weight;
                            b += (b - lum) * weight;
                        }
                    }

                    // 9. Sepia
                    if (sepiaFactor > 0.0)
                    {
                        double sr = (r * 0.393) + (g * 0.769) + (b * 0.189);
                        double sg = (r * 0.349) + (g * 0.686) + (b * 0.168);
                        double sb = (r * 0.272) + (g * 0.534) + (b * 0.131);
                        r = r * (1.0 - sepiaFactor) + sr * sepiaFactor;
                        g = g * (1.0 - sepiaFactor) + sg * sepiaFactor;
                        b = b * (1.0 - sepiaFactor) + sb * sepiaFactor;
                    }

                    // 9b. Miękka Mgła / Poświata Poranka (Morning Glow)
                    if (glowFactor > 0.0)
                    {
                        double lumGlow = 0.299 * r + 0.587 * g + 0.114 * b;
                        double hazeBoost = glowFactor * 0.18 * (0.4 + 0.6 * lumGlow);
                        r = r * (1.0 - glowFactor * 0.12) + hazeBoost + (glowFactor * 0.04);
                        g = g * (1.0 - glowFactor * 0.12) + hazeBoost + (glowFactor * 0.03);
                        b = b * (1.0 - glowFactor * 0.12) + hazeBoost * 0.90;
                    }

                    // 9c. Dehaze (Usuwanie zamglenia atmosferycznego)
                    if (dehazeFactor != 0.0)
                    {
                        double minCh = Math.Min(r, Math.Min(g, b));
                        double hazeEst = Math.Clamp(minCh, 0.0, 0.9);
                        double t = Math.Clamp(1.0 - dehazeFactor * 0.65 * hazeEst, 0.25, 1.5);
                        double airlight = 0.92;
                        r = ((r - airlight) / t) + airlight;
                        g = ((g - airlight) / t) + airlight;
                        b = ((b - airlight) / t) + airlight;
                        double dLum = 0.299 * r + 0.587 * g + 0.114 * b;
                        double satBoost = 1.0 + dehazeFactor * 0.25;
                        r = dLum + (r - dLum) * satBoost;
                        g = dLum + (g - dLum) * satBoost;
                        b = dLum + (b - dLum) * satBoost;
                    }

                    // 9d. 3D LUT (.cube)
                    if (lutToUse != null && lutStrength > 0.001)
                    {
                        lutToUse.Apply(ref r, ref g, ref b, lutStrength);
                    }

                    // 10. Ziarno
                    if (grainFactor > 0.0)
                    {
                        seed = (seed * 1103515245 + 12345) & 0x7fffffff;
                        double noise = ((seed / (double)0x7fffffff) - 0.5) * grainFactor;
                        r += noise;
                        g += noise;
                        b += noise;
                    }

                    // 11. Winieta
                    if (vigStrength != 0.0)
                    {
                        double dx = x - centerX;
                        double dist = Math.Sqrt(dx * dx + dy * dy) / maxDist;
                        double v = 1.0 + (dist * dist * vigStrength * 0.65);
                        r *= v; g *= v; b *= v;
                    }

                    dstPixels[i] = (byte)Math.Clamp((int)(b * 255.0), 0, 255);
                    dstPixels[i + 1] = (byte)Math.Clamp((int)(g * 255.0), 0, 255);
                    dstPixels[i + 2] = (byte)Math.Clamp((int)(r * 255.0), 0, 255);
                    dstPixels[i + 3] = a;
                }
            });

            // 11.0 Punktowy retusz plamek / paprochów matrycy (Spot Healing)
            if (p.HealSpots != null && p.HealSpots.Count > 0)
            {
                ApplySpotHealing(dstPixels, width, height, stride, p.HealSpots, splitPixelX);
            }

            // 11a. PRAWDZIWY MIKROKONTRAST (Clarity - szeroki promień lokalny na tonach średnich)
            if (Math.Abs(p.Clarity) > 0.5)
            {
                dstPixels = ApplyLocalContrast(dstPixels, width, height, stride, p.Clarity / 100.0, radius: 5, midtoneWeighted: true, splitPixelX);
            }

            // 11b. PRAWDZIWE WYOSTRZANIE KRAWĘDZI (Unsharp Mask - precyzyjny promień 1px)
            if (p.Sharpen > 0.5)
            {
                dstPixels = ApplyUnsharpMask(dstPixels, width, height, stride, (p.Sharpen / 100.0) * 1.4, splitPixelX);
            }

            // 11c. Redukcja szumów (Noise Reduction)
            if (p.NoiseReduction > 0.5)
            {
                double nrAlpha = Math.Clamp(p.NoiseReduction / 100.0, 0.0, 0.85);
                byte[] smoothed = new byte[dstPixels.Length];
                Array.Copy(dstPixels, smoothed, dstPixels.Length);

                Parallel.For(1, height - 1, y =>
                {
                    int row = y * stride;
                    int prevRow = (y - 1) * stride;
                    int nextRow = (y + 1) * stride;
                    for (int x = 1; x < width - 1; x++)
                    {
                        if (splitPixelX > 0 && x <= splitPixelX + 1) continue;
                        int i = row + x * 4;
                        for (int c = 0; c < 3; c++)
                        {
                            int sum = dstPixels[prevRow + (x - 1) * 4 + c] + dstPixels[prevRow + x * 4 + c] + dstPixels[prevRow + (x + 1) * 4 + c]
                                    + dstPixels[row + (x - 1) * 4 + c]     + dstPixels[i + c]               + dstPixels[row + (x + 1) * 4 + c]
                                    + dstPixels[nextRow + (x - 1) * 4 + c] + dstPixels[nextRow + x * 4 + c] + dstPixels[nextRow + (x + 1) * 4 + c];
                            double avg = sum / 9.0;
                            smoothed[i + c] = (byte)Math.Clamp((int)(dstPixels[i + c] * (1.0 - nrAlpha) + avg * nrAlpha), 0, 255);
                        }
                    }
                });
                dstPixels = smoothed;
            }

            // 11d. Korekcja perspektywy pionowej (Keystone)
            if (Math.Abs(p.PerspectiveVertical) > 0.2)
            {
                byte[] warped = new byte[dstPixels.Length];
                double k = p.PerspectiveVertical / 100.0 * 0.28;
                Parallel.For(0, height, y =>
                {
                    double ny = (double)y / height;
                    double rowScale = 1.0 + k * (0.5 - ny);
                    int dstRow = y * stride;
                    for (int x = 0; x < width; x++)
                    {
                        double nx = (x - centerX) / rowScale + centerX;
                        int sx = (int)Math.Round(nx);
                        int di = dstRow + x * 4;
                        if (sx >= 0 && sx < width)
                        {
                            int si = dstRow + sx * 4;
                            warped[di] = dstPixels[si];
                            warped[di + 1] = dstPixels[si + 1];
                            warped[di + 2] = dstPixels[si + 2];
                            warped[di + 3] = dstPixels[si + 3];
                        }
                        else
                        {
                            warped[di] = 18; warped[di + 1] = 18; warped[di + 2] = 18; warped[di + 3] = 255;
                        }
                    }
                });
                dstPixels = warped;
            }

            // 11e. Ostrzeganie o przepałach i smolistych czerniach (klawisz J - tylko podgląd)
            if (p.ShowClipping)
            {
                Parallel.For(0, height, y =>
                {
                    int row = y * stride;
                    for (int x = 0; x < width; x++)
                    {
                        if (splitPixelX > 0 && x <= splitPixelX + 1) continue;
                        int i = row + x * 4;
                        byte b = dstPixels[i];
                        byte g = dstPixels[i + 1];
                        byte r = dstPixels[i + 2];
                        if (r >= 253 && g >= 253 && b >= 253)
                        {
                            dstPixels[i] = 20; dstPixels[i + 1] = 20; dstPixels[i + 2] = 255; // Czerwony (przepał)
                        }
                        else if (r <= 2 && g <= 2 && b <= 2)
                        {
                            dstPixels[i] = 255; dstPixels[i + 1] = 90; dstPixels[i + 2] = 20; // Niebieski (czernie)
                        }
                    }
                });
            }

            WriteableBitmap result = new WriteableBitmap(width, height, formatted.DpiX, formatted.DpiY, PixelFormats.Bgra32, null);
            result.WritePixels(new Int32Rect(0, 0, width, height), dstPixels, stride, 0);
            result.Freeze();

            BitmapSource finalBmp = result;

            double totalAngle = p.Rotation + p.StraightenAngle;
            if (totalAngle != 0)
            {
                TransformedBitmap rotated = new TransformedBitmap(finalBmp, new RotateTransform(totalAngle));
                rotated.Freeze();
                finalBmp = rotated;
            }

            if (p.FlipHorizontal || p.FlipVertical)
            {
                TransformedBitmap flipped = new TransformedBitmap(finalBmp, new ScaleTransform(p.FlipHorizontal ? -1 : 1, p.FlipVertical ? -1 : 1));
                flipped.Freeze();
                finalBmp = flipped;
            }

            // 12. Nakładanie znaku wodnego (Tekst lub Logo PNG)
            if (p.EnableWatermark && (!string.IsNullOrWhiteSpace(p.WatermarkText) || (!string.IsNullOrWhiteSpace(p.WatermarkLogoPath) && File.Exists(p.WatermarkLogoPath))))
            {
                finalBmp = RenderWatermark(finalBmp, p.WatermarkText, p.WatermarkLogoPath, p.WatermarkOpacity, p.WatermarkPosition);
            }

            // 13. Ramka / Passe-partout
            if (p.EnableFrame && p.FrameWidthPercent > 0.2)
            {
                finalBmp = RenderFrame(finalBmp, p.FrameWidthPercent, p.FrameColorIndex);
            }

            return finalBmp;
        }

        private static void ApplySpotHealing(byte[] pixels, int width, int height, int stride, List<SpotHealPoint> spots, int splitPixelX)
        {
            foreach (var spot in spots)
            {
                int cx = Math.Clamp((int)(spot.NormX * width), 2, width - 3);
                int cy = Math.Clamp((int)(spot.NormY * height), 2, height - 3);
                int rPx = Math.Clamp((int)(spot.RadiusNorm * Math.Max(width, height)), 3, 60);
                int outerR = rPx + Math.Max(3, rPx / 2);

                // Próbkowanie czystego pierścienia wokół plamki
                double sumR = 0, sumG = 0, sumB = 0;
                int ringCount = 0;
                int yMinRing = Math.Max(0, cy - outerR);
                int yMaxRing = Math.Min(height - 1, cy + outerR);
                int xMinRing = Math.Max(0, cx - outerR);
                int xMaxRing = Math.Min(width - 1, cx + outerR);

                for (int y = yMinRing; y <= yMaxRing; y++)
                {
                    int dy = y - cy;
                    for (int x = xMinRing; x <= xMaxRing; x++)
                    {
                        int dx = x - cx;
                        double dist = Math.Sqrt(dx * dx + dy * dy);
                        if (dist > rPx && dist <= outerR)
                        {
                            int idx = y * stride + x * 4;
                            sumB += pixels[idx];
                            sumG += pixels[idx + 1];
                            sumR += pixels[idx + 2];
                            ringCount++;
                        }
                    }
                }

                if (ringCount == 0) continue;
                double avgB = sumB / ringCount;
                double avgG = sumG / ringCount;
                double avgR = sumR / ringCount;

                // Miękkie wtapianie (radial feather) z lekką teksturą z sąsiedztwa
                int yMin = Math.Max(0, cy - rPx);
                int yMax = Math.Min(height - 1, cy + rPx);
                int xMin = Math.Max(0, cx - rPx);
                int xMax = Math.Min(width - 1, cx + rPx);

                for (int y = yMin; y <= yMax; y++)
                {
                    int dy = y - cy;
                    for (int x = xMin; x <= xMax; x++)
                    {
                        if (splitPixelX > 0 && x <= splitPixelX + 1) continue;
                        int dx = x - cx;
                        double dist = Math.Sqrt(dx * dx + dy * dy);
                        if (dist <= rPx)
                        {
                            double t = dist / rPx;
                            double alpha = Math.Clamp(1.0 - t * t, 0.0, 1.0);
                            int idx = y * stride + x * 4;
                            // Delikatne próbkowanie odbitego piksela spoza koła dla zachowania ziarna
                            int srcX = Math.Clamp(cx + (int)((dx >= 0 ? 1 : -1) * (rPx + 2)), 0, width - 1);
                            int srcY = Math.Clamp(cy + (int)((dy >= 0 ? 1 : -1) * (rPx + 2)), 0, height - 1);
                            int sIdx = srcY * stride + srcX * 4;

                            double targetB = avgB * 0.72 + pixels[sIdx] * 0.28;
                            double targetG = avgG * 0.72 + pixels[sIdx + 1] * 0.28;
                            double targetR = avgR * 0.72 + pixels[sIdx + 2] * 0.28;

                            pixels[idx]     = (byte)Math.Clamp((int)(pixels[idx]     * (1.0 - alpha) + targetB * alpha), 0, 255);
                            pixels[idx + 1] = (byte)Math.Clamp((int)(pixels[idx + 1] * (1.0 - alpha) + targetG * alpha), 0, 255);
                            pixels[idx + 2] = (byte)Math.Clamp((int)(pixels[idx + 2] * (1.0 - alpha) + targetR * alpha), 0, 255);
                        }
                    }
                }
            }
        }

        private static byte[] ApplyUnsharpMask(byte[] src, int width, int height, int stride, double amount, int splitPixelX)
        {
            byte[] dst = new byte[src.Length];
            Array.Copy(src, dst, src.Length);

            Parallel.For(1, height - 1, y =>
            {
                int row = y * stride;
                int prevRow = (y - 1) * stride;
                int nextRow = (y + 1) * stride;
                for (int x = 1; x < width - 1; x++)
                {
                    if (splitPixelX > 0 && x <= splitPixelX + 1) continue;
                    int i = row + x * 4;
                    for (int c = 0; c < 3; c++)
                    {
                        // 3x3 Gaussian-like kernel: (1 2 1 / 2 4 2 / 1 2 1) / 16
                        int blur = (src[prevRow + (x - 1) * 4 + c] + 2 * src[prevRow + x * 4 + c] + src[prevRow + (x + 1) * 4 + c]
                                  + 2 * src[row + (x - 1) * 4 + c] + 4 * src[i + c]               + 2 * src[row + (x + 1) * 4 + c]
                                  + src[nextRow + (x - 1) * 4 + c] + 2 * src[nextRow + x * 4 + c] + src[nextRow + (x + 1) * 4 + c]) >> 4;
                        double diff = src[i + c] - blur;
                        if (Math.Abs(diff) < 3.0) diff = 0; // Próg chroniący przed wzmacnianiem szumu
                        dst[i + c] = (byte)Math.Clamp((int)(src[i + c] + diff * amount), 0, 255);
                    }
                }
            });
            return dst;
        }

        private static byte[] ApplyLocalContrast(byte[] src, int width, int height, int stride, double strength, int radius, bool midtoneWeighted, int splitPixelX)
        {
            // Szybki separowalny box-blur (poziomo -> pionowo)
            byte[] temp = new byte[src.Length];
            byte[] blurred = new byte[src.Length];
            int diam = radius * 2 + 1;

            Parallel.For(0, height, y =>
            {
                int row = y * stride;
                int sumB = 0, sumG = 0, sumR = 0;
                for (int k = -radius; k <= radius; k++)
                {
                    int sx = Math.Clamp(k, 0, width - 1) * 4;
                    sumB += src[row + sx];
                    sumG += src[row + sx + 1];
                    sumR += src[row + sx + 2];
                }
                for (int x = 0; x < width; x++)
                {
                    int i = row + x * 4;
                    temp[i] = (byte)(sumB / diam);
                    temp[i + 1] = (byte)(sumG / diam);
                    temp[i + 2] = (byte)(sumR / diam);
                    temp[i + 3] = src[i + 3];

                    int remX = Math.Clamp(x - radius, 0, width - 1) * 4;
                    int addX = Math.Clamp(x + radius + 1, 0, width - 1) * 4;
                    sumB += src[row + addX] - src[row + remX];
                    sumG += src[row + addX + 1] - src[row + remX + 1];
                    sumR += src[row + addX + 2] - src[row + remX + 2];
                }
            });

            Parallel.For(0, width, x =>
            {
                int col = x * 4;
                int sumB = 0, sumG = 0, sumR = 0;
                for (int k = -radius; k <= radius; k++)
                {
                    int sy = Math.Clamp(k, 0, height - 1) * stride + col;
                    sumB += temp[sy];
                    sumG += temp[sy + 1];
                    sumR += temp[sy + 2];
                }
                for (int y = 0; y < height; y++)
                {
                    int i = y * stride + col;
                    blurred[i] = (byte)(sumB / diam);
                    blurred[i + 1] = (byte)(sumG / diam);
                    blurred[i + 2] = (byte)(sumR / diam);

                    int remY = Math.Clamp(y - radius, 0, height - 1) * stride + col;
                    int addY = Math.Clamp(y + radius + 1, 0, height - 1) * stride + col;
                    sumB += temp[addY] - temp[remY];
                    sumG += temp[addY + 1] - temp[remY + 1];
                    sumR += temp[addY + 2] - temp[remY + 2];
                }
            });

            byte[] dst = new byte[src.Length];
            double mult = strength * 0.75;

            Parallel.For(0, height, y =>
            {
                int row = y * stride;
                for (int x = 0; x < width; x++)
                {
                    int i = row + x * 4;
                    if (splitPixelX > 0 && x <= splitPixelX + 1)
                    {
                        dst[i] = src[i]; dst[i + 1] = src[i + 1]; dst[i + 2] = src[i + 2]; dst[i + 3] = src[i + 3];
                        continue;
                    }

                    double lum = (0.299 * src[i + 2] + 0.587 * src[i + 1] + 0.114 * src[i]) / 255.0;
                    double w = midtoneWeighted ? (1.0 - Math.Abs(lum - 0.5) * 1.4) : 1.0;
                    w = Math.Clamp(w, 0.25, 1.0) * mult;

                    dst[i] = (byte)Math.Clamp((int)(src[i] + (src[i] - blurred[i]) * w), 0, 255);
                    dst[i + 1] = (byte)Math.Clamp((int)(src[i + 1] + (src[i + 1] - blurred[i + 1]) * w), 0, 255);
                    dst[i + 2] = (byte)Math.Clamp((int)(src[i + 2] + (src[i + 2] - blurred[i + 2]) * w), 0, 255);
                    dst[i + 3] = src[i + 3];
                }
            });

            return dst;
        }

        private static BitmapSource RenderWatermark(BitmapSource source, string text, string logoPath, double opacity, int position)
        {
            int w = source.PixelWidth;
            int h = source.PixelHeight;
            double margin = w * 0.025;

            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawImage(source, new Rect(0, 0, w, h));

                if (!string.IsNullOrWhiteSpace(logoPath) && File.Exists(logoPath))
                {
                    try
                    {
                        var logo = new BitmapImage();
                        logo.BeginInit();
                        logo.UriSource = new Uri(logoPath);
                        logo.CacheOption = BitmapCacheOption.OnLoad;
                        logo.EndInit();
                        logo.Freeze();

                        double targetW = Math.Max(40, w * 0.14);
                        double targetH = targetW * ((double)logo.PixelHeight / Math.Max(1, logo.PixelWidth));

                        double lx = w - targetW - margin;
                        double ly = h - targetH - margin;
                        if (position == 1) lx = margin;
                        else if (position == 2) { lx = (w - targetW) / 2.0; ly = (h - targetH) / 2.0; }

                        dc.PushOpacity(Math.Clamp(opacity, 0.05, 1.0));
                        dc.DrawImage(logo, new Rect(lx, ly, targetW, targetH));
                        dc.Pop();
                    }
                    catch { }
                }
                else if (!string.IsNullOrWhiteSpace(text))
                {
                    double fontSize = Math.Max(16, w * 0.024);
                    var typeface = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
                    byte alpha = (byte)Math.Clamp((int)(opacity * 255), 20, 255);
                    var brush = new SolidColorBrush(Color.FromArgb(alpha, 255, 255, 255));
                    var shadowBrush = new SolidColorBrush(Color.FromArgb((byte)(alpha * 0.7), 0, 0, 0));

                    var ft = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, fontSize, brush, 1.0);
                    var ftShadow = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, fontSize, shadowBrush, 1.0);

                    double x = w - ft.Width - margin;
                    double y = h - ft.Height - margin;
                    if (position == 1) x = margin;
                    else if (position == 2) { x = (w - ft.Width) / 2.0; y = (h - ft.Height) / 2.0; }

                    dc.DrawText(ftShadow, new Point(x + 2, y + 2));
                    dc.DrawText(ft, new Point(x, y));
                }
            }

            var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(visual);
            rtb.Freeze();
            return rtb;
        }

        private static BitmapSource RenderFrame(BitmapSource source, double widthPercent, int colorIndex)
        {
            int w = source.PixelWidth;
            int h = source.PixelHeight;
            int border = Math.Max(4, (int)(Math.Min(w, h) * (widthPercent / 100.0)));
            int newW = w + border * 2;
            int newH = h + border * 2;

            Brush bg = colorIndex switch
            {
                1 => new SolidColorBrush(Color.FromRgb(18, 18, 18)),
                2 => new SolidColorBrush(Color.FromRgb(245, 240, 228)),
                _ => Brushes.White
            };

            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(bg, null, new Rect(0, 0, newW, newH));
                dc.DrawImage(source, new Rect(border, border, w, h));
            }

            var rtb = new RenderTargetBitmap(newW, newH, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(visual);
            rtb.Freeze();
            return rtb;
        }

        public static BitmapSource ResizeIfNeeded(BitmapSource source, int maxSidePx)
        {
            if (maxSidePx <= 0) return source;
            int maxDim = Math.Max(source.PixelWidth, source.PixelHeight);
            if (maxDim <= maxSidePx) return source;

            double scale = (double)maxSidePx / maxDim;
            var resized = new TransformedBitmap(source, new ScaleTransform(scale, scale));
            resized.Freeze();
            return resized;
        }

        public static void SaveToFile(BitmapSource source, string targetPath, int quality = 95, bool embedSRGB = true)
        {
            string ext = System.IO.Path.GetExtension(targetPath).ToLowerInvariant();
            BitmapEncoder encoder;

            if (ext == ".png")
            {
                encoder = new PngBitmapEncoder();
            }
            else if (ext == ".bmp")
            {
                encoder = new BmpBitmapEncoder();
            }
            else if (ext == ".tif" || ext == ".tiff")
            {
                encoder = new TiffBitmapEncoder();
            }
            else
            {
                encoder = new JpegBitmapEncoder { QualityLevel = quality };
            }

            BitmapSource outputBitmap = source;
            if (source.Format != PixelFormats.Bgra32)
            {
                outputBitmap = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
            }

            if (embedSRGB)
            {
                try
                {
                    var colorContexts = new ReadOnlyCollection<ColorContext>(new List<ColorContext>
                    {
                        new ColorContext(PixelFormats.Bgra32)
                    });

                    encoder.Frames.Add(BitmapFrame.Create(outputBitmap, null, null, colorContexts));
                }
                catch
                {
                    encoder.Frames.Add(BitmapFrame.Create(outputBitmap));
                }
            }
            else
            {
                encoder.Frames.Add(BitmapFrame.Create(outputBitmap));
            }

            using (var stream = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                encoder.Save(stream);
            }
        }
    }
}
