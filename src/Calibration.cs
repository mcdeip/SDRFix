using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Text;

namespace SdrBrightness
{
    // What a meter found a display needs: how much to scale its red, green and blue light at each brightness so
    // grey comes out as the white that was asked for, at the right brightness, and a matrix that corrects its colors.
    // In HDR mode a display is sent absolute brightness, so one calibration fits every SDR brightness step.
    sealed class Calibration
    {
        const double MinGain = 0.3, MaxGain = 2;

        public DateTime Date;
        public int Kelvin;       // the white it leads to
        public double[] Nits;    // measured brightnesses, darkest first
        public double[][] Gains; // for each: red, green, blue
        public double[,] Matrix; // linear BT.2020 RGB in and out; grey passes through unchanged

        public static readonly double[,] NoMatrix = { { 1, 0, 0 }, { 0, 1, 0 }, { 0, 0, 1 } };

        // Between two measured brightnesses the gain blends; outside them the nearest one holds.
        public double Gain(int channel, double nits)
        {
            int last = Nits.Length - 1;
            if (nits <= Nits[0])
                return Gains[0][channel];
            if (nits >= Nits[last])
                return Gains[last][channel];
            int i = 1;
            while (Nits[i] < nits)
                i++;
            double a = ProfileGenerator.NitsToPq(Nits[i - 1]), b = ProfileGenerator.NitsToPq(Nits[i]);
            double t = (ProfileGenerator.NitsToPq(nits) - a) / (b - a);
            return Gains[i - 1][channel] + t * (Gains[i][channel] - Gains[i - 1][channel]);
        }

        public static double Clamp(double gain)
        {
            return Math.Max(MinGain, Math.Min(MaxGain, gain));
        }

        // "2026-12-27|6500|<matrix, 9 numbers>|<nits red green blue>|<nits red green blue>|...", as stored in the settings.
        public override string ToString()
        {
            var parts = new List<string> { Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), Join(new double[] { Kelvin }), Join(Matrix.Cast<double>()) };
            for (int i = 0; i < Nits.Length; i++)
                parts.Add(Join(new[] { Nits[i] }.Concat(Gains[i])));
            return string.Join("|", parts.ToArray());
        }

        static string Join(IEnumerable<double> values)
        {
            return string.Join(" ", values.Select(v => v.ToString("0.######", CultureInfo.InvariantCulture)).ToArray());
        }

        // Null for anything that isn't a usable calibration.
        public static Calibration Parse(string text)
        {
            string[] parts = (text ?? "").Split('|');
            var c = new Calibration { Matrix = new double[3, 3] };
            if (parts.Length < 5 || !DateTime.TryParseExact(parts[0], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out c.Date))
                return null;
            double[] kelvin = Numbers(parts[1], 1), matrix = Numbers(parts[2], 9);
            double[][] rows = parts.Skip(3).Select(p => Numbers(p, 4)).ToArray();
            if (kelvin == null || kelvin[0] < WhitePoint.Min || kelvin[0] > WhitePoint.Max || matrix == null || rows.Any(r => r == null))
                return null;
            c.Kelvin = (int)kelvin[0];
            Buffer.BlockCopy(matrix, 0, c.Matrix, 0, 9 * sizeof(double));
            c.Nits = rows.Select(r => r[0]).ToArray();
            c.Gains = rows.Select(r => r.Skip(1).ToArray()).ToArray();
            for (int i = 0; i < rows.Length; i++)
                if (c.Nits[i] <= (i == 0 ? 0 : c.Nits[i - 1]) || c.Gains[i].Any(g => g != Clamp(g)))
                    return null;
            return c;
        }

        static double[] Numbers(string text, int count)
        {
            string[] parts = text.Split(' ');
            var values = new double[count];
            if (parts.Length != count)
                return null;
            for (int i = 0; i < count; i++)
                if (!double.TryParse(parts[i], NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out values[i]))
                    return null;
            return values;
        }
    }

    // How a display measured: its white's color temperature, and the average error of its greys and colors
    // (Delta E ITP, where 1 is about the smallest difference the eye can see).
    sealed class CalibrationSummary
    {
        public int Kelvin;
        public double GreyError, ColorError;
    }

    // Works out a Calibration by showing patches and reading them, whatever does the showing and reading.
    // Three rounds: as it is, with greys corrected, and with that refined and colors corrected too.
    sealed class Calibrator
    {
        // Patches are ordinary SDR colors shown with the SDR slider at 100, which puts white at 480 nits.
        public const int Slider = 100;
        static readonly double White = HdrDisplay.NitsFromSlider(Slider);
        static readonly double[] GreyNits = { 0.5, 1, 2, 4, 8, 15, 30, 50, 80, 120, 170, 230, 300, 380, 460 };
        // The codes in the color patches: a third of white's light, and a seventh of that for the colors that are
        // "off". Fully off would ask some displays for a purer color than they have, and what they show instead
        // says nothing about how they mix the colors they do have.
        const int ColorLevel = 152, ColorLow = 60;
        static readonly int[] ColorMasks = { 1, 2, 4, 6, 5, 3 }; // red, green, blue, cyan, magenta, yellow

        static readonly double[,] Rgb2020 = ProfileGenerator.RgbToXyz(new Primaries
            { Rx = 0.708, Ry = 0.292, Gx = 0.170, Gy = 0.797, Bx = 0.131, By = 0.046, Wx = 0.3127, Wy = 0.3290 });
        public static readonly double[,] XyzTo2020 = ProfileGenerator.Invert(Rgb2020);
        static readonly double[,] SrgbTo2020 = ProfileGenerator.Multiply(XyzTo2020, ProfileGenerator.RgbToXyz(Primaries.Srgb()));

        readonly Func<Color, double[]> measure; // shows a color and returns its XYZ in nits
        readonly Action<Calibration> apply;     // makes the display use a correction, or none for null
        readonly int[] codes;                   // the grey patches
        readonly int kelvin;
        readonly double[,] target;              // linear BT.2020 light to the XYZ it should measure as, with the wanted white
        int done;

        public Action<int, int> Progress; // readings taken, readings in all
        public CalibrationSummary Before, After;
        public readonly StringBuilder Report = new StringBuilder(); // every reading, for looking into a bad result

        public Calibrator(int peakNits, int kelvin, Func<Color, double[]> measure, Action<Calibration> apply)
        {
            double[] white = WhitePoint.Rgb(kelvin);
            target = ProfileGenerator.Multiply(Rgb2020, new[,] { { white[0], 0, 0 }, { 0, white[1], 0 }, { 0, 0, white[2] } });
            this.kelvin = kelvin;
            this.measure = measure;
            this.apply = apply;
            codes = GreyNits.Where(n => n <= 0.95 * peakNits).Select(n => CodeFor(n)).Distinct().ToArray();
        }

        static int CodeFor(double nits)
        {
            return (int)Math.Round(255 * ProfileGenerator.SrgbEncode(nits / White));
        }

        // The light Windows sends for an SDR code while the slider is at 100.
        static double NitsFor(int code)
        {
            double v = code / 255.0;
            return White * (v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4));
        }

        double[] Read(Color color)
        {
            double[] xyz = measure(color);
            done++;
            if (Progress != null)
                Progress(done, 1 + 3 * (codes.Length + ColorMasks.Length));
            Report.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0},{1},{2} {3:0.0000} {4:0.0000} {5:0.0000}", color.R, color.G, color.B, xyz[0], xyz[1], xyz[2]));
            return xyz;
        }

        double[][] ReadGreys()
        {
            return codes.Select(c => Read(Color.FromArgb(c, c, c))).ToArray();
        }

        double[][] ReadColors()
        {
            return ColorMasks.Select(m => Read(Color.FromArgb(ColorCode(m, 0), ColorCode(m, 1), ColorCode(m, 2)))).ToArray();
        }

        static int ColorCode(int mask, int channel)
        {
            return (mask >> channel & 1) == 1 ? ColorLevel : ColorLow;
        }

        // The linear BT.2020 light, in nits, that Windows sends for each color patch.
        static readonly double[][] ColorLight = ColorMasks.Select(m =>
            ProfileGenerator.Apply(SrgbTo2020, Enumerable.Range(0, 3).Select(c => NitsFor(ColorCode(m, c))).ToArray())).ToArray();

        public Calibration Run()
        {
            double[] nits = codes.Select(c => NitsFor(c)).ToArray();
            apply(null);
            double black = Read(Color.Black)[1];
            if (black > 0.3)
                throw new CalibrationException("The meter sees " + black.ToString("0.0", CultureInfo.InvariantCulture) + " nits on black · keep room light out");
            double[][] greys = ReadGreys(), colors = ReadColors();

            // Which brightnesses to use: not so dark that the display's black gets in the way, and not where the
            // display runs out of brightness, since no correction can bring that back.
            double[] ratios = nits.Select((n, i) => greys[i][1] / n).ToArray();
            // Compared with its middle greys: many displays show dark ones far too bright.
            double[] middle = ratios.Where((r, i) => nits[i] >= 40 && nits[i] <= 130).OrderBy(r => r).ToArray();
            double typical = middle[middle.Length / 2];
            if (typical < 0.6 || typical > 1.5)
                throw new CalibrationException("The readings are " + (100 * typical).ToString("0", CultureInfo.InvariantCulture) + "% of what was shown · is the meter flat on the square?");
            int first = 0, count = nits.Length;
            while (nits[first] < 10 * black)
                first++;
            for (int i = nits.Length - 1; i > 0 && nits[i] > 130 && ratios[i] < 0.9 * typical; i--)
                count = i;
            count -= first;
            nits = nits.Skip(first).Take(count).ToArray();
            Func<double[][], double[][]> used = readings => readings.Skip(first).Take(count).ToArray();
            greys = used(greys);

            double[,] toRgb = ToRgb(colors);
            ColorMatrix(toRgb); // stops here if the colors make no sense
            var result = new Calibration
            {
                Date = DateTime.Today,
                Kelvin = kelvin,
                Nits = nits,
                Gains = nits.Select(n => new double[] { 1, 1, 1 }).ToArray(),
                Matrix = Calibration.NoMatrix,
            };

            double[][] firstGains = result.Gains = Refine(result.Gains, nits, greys, toRgb);
            apply(result);
            double[][] secondGreys = used(ReadGreys()), secondColors = ReadColors();

            // A white far from the display's own needs more of one color than it may have left near its peak.
            // Drop the brightnesses where that color fell short; they'll use the gains of the ones below.
            int reached = nits.Length;
            for (int i = nits.Length - 1; i > 0 && nits[i] > 100 && Shortfall(nits[i], secondGreys[i], toRgb) < 0.92; i--)
                reached = i;
            if (reached < nits.Length)
            {
                count = reached;
                nits = nits.Take(count).ToArray();
                greys = greys.Take(count).ToArray();
                secondGreys = secondGreys.Take(count).ToArray();
                firstGains = firstGains.Take(count).ToArray();
                result.Nits = nits;
            }
            result.Gains = Refine(firstGains, nits, secondGreys, toRgb);
            result.Matrix = ColorMatrix(ToRgb(secondColors));
            apply(result);
            double[][] lastGreys = used(ReadGreys()), lastColors = ReadColors();

            Before = Summarize(nits, greys, colors);

            After = Summarize(nits, lastGreys, lastColors);
            CalibrationSummary second = Summarize(nits, secondGreys, secondColors);
            if (second.GreyError < After.GreyError)
            {
                // Refining only chased the meter's noise.
                result.Gains = firstGains;
                After.GreyError = second.GreyError;
            }
            if (second.ColorError <= After.ColorError)
            {
                // Correcting the greys was all the colors needed. Grey is the same without the matrix.
                result.Matrix = Calibration.NoMatrix;
                After.ColorError = second.ColorError;
            }
            if (After.GreyError > Before.GreyError)
                throw new CalibrationException(Before.GreyError < 1.5 ? "This display is already accurate · it doesn't need a calibration"
                    : "It didn't get better · let the display warm up and try again");
            return result;
        }

        // From measured XYZ to the linear BT.2020 light that makes the display show it: the best fit to the color patches.
        static double[,] ToRgb(double[][] colors)
        {
            double[,] shown = new double[3, 3], sent = new double[3, 3];
            for (int i = 0; i < colors.Length; i++)
                for (int r = 0; r < 3; r++)
                    for (int c = 0; c < 3; c++)
                    {
                        shown[r, c] += colors[i][r] * ColorLight[i][c];
                        sent[r, c] += ColorLight[i][r] * ColorLight[i][c];
                    }
            return ProfileGenerator.Multiply(sent, ProfileGenerator.Invert(shown));
        }

        // How much of the light grey should have had is there, for the color that's furthest behind.
        double Shortfall(double nits, double[] grey, double[,] toRgb)
        {
            double[] want = ProfileGenerator.Apply(toRgb, Target(nits, nits, nits)), got = ProfileGenerator.Apply(toRgb, grey);
            return got.Select((g, c) => g / want[c]).Min();
        }

        // Scales each gain by what's missing: the light grey should have had over the light it had.
        double[][] Refine(double[][] gains, double[] nits, double[][] greys, double[,] toRgb)
        {
            return gains.Select((g, i) =>
            {
                double[] want = ProfileGenerator.Apply(toRgb, Target(nits[i], nits[i], nits[i])), got = ProfileGenerator.Apply(toRgb, greys[i]);
                return g.Select((gain, c) => got[c] > 0 ? Calibration.Clamp(gain * want[c] / got[c]) : gain).ToArray();
            }).ToArray();
        }

        // The mix of red, green and blue that makes the display show each color as intended. Its rows add up to 1,
        // so it leaves grey to the gains, which follow the display's brightness more closely.
        double[,] ColorMatrix(double[,] toRgb)
        {
            double[,] m = ProfileGenerator.Multiply(toRgb, target);
            for (int r = 0; r < 3; r++)
            {
                double sum = m[r, 0] + m[r, 1] + m[r, 2];
                for (int c = 0; c < 3; c++)
                {
                    m[r, c] /= sum;
                    if (double.IsNaN(m[r, c]) || Math.Abs(m[r, c] - (r == c ? 1 : 0)) > 0.25)
                        throw new CalibrationException("The color readings don't add up · is the meter flat on the square?");
                }
            }
            return m;
        }

        // The XYZ that linear BT.2020 light, in nits, should measure as.
        double[] Target(double r, double g, double b)
        {
            return ProfileGenerator.Apply(target, new[] { r, g, b });
        }

        CalibrationSummary Summarize(double[] nits, double[][] greys, double[][] colors)
        {
            // White's color temperature: the average of the greys that are bright enough to look white. A single one
            // can be 50 K off just because the signal to the display is rounded to 10 bits.
            double[][] whites = greys.Where((g, i) => nits[i] >= Math.Min(25, nits.Last())).Select(g => g.Select(v => v / g.Sum()).ToArray()).ToArray();
            double[] white = Enumerable.Range(0, 3).Select(c => whites.Average(w => w[c])).ToArray();
            return new CalibrationSummary
            {
                Kelvin = WhitePoint.KelvinOf(white),
                GreyError = nits.Select((level, i) => DeltaE(greys[i], Target(level, level, level))).Average(),
                ColorError = ColorLight.Select((l, i) => DeltaE(colors[i], Target(l[0], l[1], l[2]))).Average(),
            };
        }

        // Delta E ITP (ITU-R BT.2124) between two XYZ values in nits.
        public static double DeltaE(double[] a, double[] b)
        {
            double[] p = Itp(a), q = Itp(b);
            return 720 * Math.Sqrt(p.Zip(q, (x, y) => (x - y) * (x - y)).Sum());
        }

        static double[] Itp(double[] xyz)
        {
            double[] c = ProfileGenerator.Apply(XyzTo2020, xyz);
            double l = ProfileGenerator.NitsToPq((1688 * c[0] + 2146 * c[1] + 262 * c[2]) / 4096);
            double m = ProfileGenerator.NitsToPq((683 * c[0] + 2951 * c[1] + 462 * c[2]) / 4096);
            double s = ProfileGenerator.NitsToPq((99 * c[0] + 309 * c[1] + 3688 * c[2]) / 4096);
            return new[] { (l + m) / 2, (6610 * l - 13613 * m + 7003 * s) / 8192, (17933 * l - 17390 * m - 543 * s) / 4096 };
        }

        // The correction in the form a profile holds it: XYZ to XYZ, applied by Windows ahead of the curves.
        public static double[,] ProfileMatrix(Calibration calibration)
        {
            return ProfileGenerator.Multiply(Rgb2020, ProfileGenerator.Multiply(calibration.Matrix, XyzTo2020));
        }
    }

    // Stops a calibration with a message for the user.
    sealed class CalibrationException : Exception
    {
        public CalibrationException(string message) : base(message)
        {
        }
    }
}
