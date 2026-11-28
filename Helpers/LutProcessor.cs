using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace FotoLabek.Helpers
{
    public class CubeLut3D
    {
        public string Name { get; set; } = string.Empty;
        public string FilePath { get; set; } = string.Empty;
        public int Size { get; private set; }
        public double[] Table { get; private set; } = Array.Empty<double>();

        public static CubeLut3D? LoadFromFile(string path)
        {
            if (!SecurityShield.ValidateCubeLutFile(path, out _)) return null;

            int size = 0;
            var values = new List<double>();
            string title = Path.GetFileNameWithoutExtension(path);

            foreach (var rawLine in File.ReadLines(path))
            {
                string line = rawLine.Trim();
                if (string.IsNullOrEmpty(line) || line.StartsWith("#")) continue;

                if (line.StartsWith("TITLE", StringComparison.OrdinalIgnoreCase))
                {
                    var t = line.Substring(5).Trim().Trim('"');
                    if (!string.IsNullOrWhiteSpace(t)) title = t;
                    continue;
                }
                if (line.StartsWith("LUT_3D_SIZE", StringComparison.OrdinalIgnoreCase))
                {
                    var parts = line.Split(new[] { ' ', '	' }, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length >= 2 && int.TryParse(parts[1], out int parsed))
                        size = parsed;
                    continue;
                }
                if (line.StartsWith("DOMAIN_", StringComparison.OrdinalIgnoreCase) || line.StartsWith("LUT_1D_", StringComparison.OrdinalIgnoreCase))
                    continue;

                var nums = line.Split(new[] { ' ', '	' }, StringSplitOptions.RemoveEmptyEntries);
                if (nums.Length == 3 &&
                    double.TryParse(nums[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double r) &&
                    double.TryParse(nums[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double g) &&
                    double.TryParse(nums[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double b))
                {
                    values.Add(r);
                    values.Add(g);
                    values.Add(b);
                }
            }

            if (size < 2 || values.Count < size * size * size * 3)
                return null;

            return new CubeLut3D
            {
                Name = title,
                FilePath = path,
                Size = size,
                Table = values.ToArray()
            };
        }

        public void Apply(ref double r, ref double g, ref double b, double strength)
        {
            if (Size < 2 || Table.Length == 0 || strength <= 0.001) return;

            double cr = Math.Clamp(r, 0.0, 1.0) * (Size - 1);
            double cg = Math.Clamp(g, 0.0, 1.0) * (Size - 1);
            double cb = Math.Clamp(b, 0.0, 1.0) * (Size - 1);

            int r0 = (int)Math.Floor(cr), r1 = Math.Min(Size - 1, r0 + 1);
            int g0 = (int)Math.Floor(cg), g1 = Math.Min(Size - 1, g0 + 1);
            int b0 = (int)Math.Floor(cb), b1 = Math.Min(Size - 1, b0 + 1);

            double dr = cr - r0;
            double dg = cg - g0;
            double db = cb - b0;

            int Idx(int ir, int ig, int ib) => ((ib * Size + ig) * Size + ir) * 3;

            int c000 = Idx(r0, g0, b0), c100 = Idx(r1, g0, b0);
            int c010 = Idx(r0, g1, b0), c110 = Idx(r1, g1, b0);
            int c001 = Idx(r0, g0, b1), c101 = Idx(r1, g0, b1);
            int c011 = Idx(r0, g1, b1), c111 = Idx(r1, g1, b1);

            double Interp(int ch)
            {
                double v00 = Table[c000 + ch] * (1 - dr) + Table[c100 + ch] * dr;
                double v10 = Table[c010 + ch] * (1 - dr) + Table[c110 + ch] * dr;
                double v01 = Table[c001 + ch] * (1 - dr) + Table[c101 + ch] * dr;
                double v11 = Table[c011 + ch] * (1 - dr) + Table[c111 + ch] * dr;
                double v0 = v00 * (1 - dg) + v10 * dg;
                double v1 = v01 * (1 - dg) + v11 * dg;
                return v0 * (1 - db) + v1 * db;
            }

            double lr = Interp(0);
            double lg = Interp(1);
            double lb = Interp(2);

            r = r * (1.0 - strength) + lr * strength;
            g = g * (1.0 - strength) + lg * strength;
            b = b * (1.0 - strength) + lb * strength;
        }
    }
}
