using System;

namespace SdrBrightness
{
    // Everything a display's own profiles add to the gamma curve: its calibration, the white it should have,
    // and a white balance set by eye.
    sealed class Correction
    {
        readonly Calibration calibration;
        readonly double[] gains = { 1, 1, 1 }; // for red, green and blue, on top of the calibration's

        public readonly string Label; // for the profiles' names in Windows, e.g. " · calibrated · 6000 K"

        // Null when there's nothing to correct: no calibration, the standard white and no white balance.
        public static Correction For(Calibration calibration, int kelvin, WhiteBalance balance)
        {
            return calibration == null && kelvin == WhitePoint.Standard && balance == null ? null : new Correction(calibration, kelvin, balance);
        }

        Correction(Calibration calibration, int kelvin, WhiteBalance balance)
        {
            this.calibration = calibration;
            // A calibration already leads to the white it was made for, and a display without one is taken to
            // have the standard white. Only the way from there to the white that's wanted is left.
            double[] from = WhitePoint.Rgb(calibration != null ? calibration.Kelvin : WhitePoint.Standard), to = WhitePoint.Rgb(kelvin);
            for (int c = 0; c < 3; c++)
                gains[c] = to[c] / from[c] * (balance != null ? balance.Gains[c] : 1);
            Label = (calibration != null ? " · calibrated" : balance != null ? " · white balanced" : "")
                + (kelvin != WhitePoint.Standard ? " · " + kelvin + " K" : "");
        }

        // What a channel's light is multiplied by at a brightness.
        public double Gain(int channel, double nits)
        {
            return gains[channel] * (calibration != null ? calibration.Gain(channel, nits) : 1);
        }

        // For the profile: XYZ to XYZ, applied by Windows ahead of the curves.
        public double[,] Matrix
        {
            get { return calibration != null ? Calibrator.ProfileMatrix(calibration) : Calibration.NoMatrix; }
        }
    }

    // White by color temperature, along daylight: 5000 K is D50, 6500 K is D65, 9300 K is D93.
    static class WhitePoint
    {
        public const int Standard = 6500, Min = 4000, Max = 10000;

        public static double[] Xy(int kelvin)
        {
            if (kelvin == Standard)
                return new[] { 0.3127, 0.3290 };
            // The CIE's formula, whose temperatures are a hair off the names (D65 is 6504 K).
            double t = kelvin * 1.4388 / 1.4380;
            double x = t <= 7000 ? 0.244063 + 99.11 / t + 2.9678e6 / (t * t) - 4.6070e9 / (t * t * t)
                : 0.237040 + 247.48 / t + 1.9018e6 / (t * t) - 2.0064e9 / (t * t * t);
            return new[] { x, -3 * x * x + 2.870 * x - 0.275 };
        }

        // The other way around, for a measured XYZ: the temperature whose white looks closest (CIE 1960 u, v),
        // to the nearest 5 K and from 3000 to 20000 K.
        public static int KelvinOf(double[] xyz)
        {
            double sum = xyz[0] + xyz[1] + xyz[2], x = xyz[0] / sum, y = xyz[1] / sum;
            int best = 0;
            double nearest = double.MaxValue;
            for (int kelvin = 3000; kelvin <= 20000; kelvin += 5)
            {
                double[] w = Xy(kelvin);
                double a = -2 * x + 12 * y + 3, b = -2 * w[0] + 12 * w[1] + 3;
                double du = 4 * x / a - 4 * w[0] / b, dv = 6 * y / a - 6 * w[1] / b, distance = du * du + dv * dv;
                if (distance < nearest)
                {
                    nearest = distance;
                    best = kelvin;
                }
            }
            return best;
        }

        // As linear BT.2020 light. It's as bright as 1, 1, 1, so SDR white keeps the slider's nits.
        public static double[] Rgb(int kelvin)
        {
            double[] xy = Xy(kelvin);
            return ProfileGenerator.Apply(Calibrator.XyzTo2020, ProfileGenerator.XyzOf(xy[0], xy[1]));
        }
    }
}
