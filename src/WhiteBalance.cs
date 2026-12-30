using System;
using System.Globalization;

namespace SdrBrightness
{
    // Moves a display's white by turning its red, green or blue down. In percent of full light; 100 leaves a color alone.
    sealed class WhiteBalance
    {
        public const double Min = 50, Max = 100;

        public readonly double Red, Green, Blue;

        public WhiteBalance(double red, double green, double blue)
        {
            Red = red;
            Green = green;
            Blue = blue;
        }

        public bool IsNeutral
        {
            get { return Red == Max && Green == Max && Blue == Max; }
        }

        // What each channel's light is multiplied by.
        public double[] Gains
        {
            get { return new[] { Red / 100, Green / 100, Blue / 100 }; }
        }

        // "96.5 98.2 100", as stored in the settings.
        public override string ToString()
        {
            return Format(Red) + " " + Format(Green) + " " + Format(Blue);
        }

        // Null for anything that isn't a usable white balance, including one that changes nothing.
        public static WhiteBalance Parse(string text)
        {
            string[] parts = (text ?? "").Split(' ');
            double r, g, b;
            if (parts.Length != 3 || !TryParsePercent(parts[0], out r) || !TryParsePercent(parts[1], out g) || !TryParsePercent(parts[2], out b))
                return null;
            var balance = new WhiteBalance(r, g, b);
            return balance.IsNeutral ? null : balance;
        }

        // Accepts a decimal comma too. Rounded to the two decimals that are shown and stored.
        public static bool TryParsePercent(string text, out double value)
        {
            if (!double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value))
                return false;
            value = Math.Round(value, 2);
            return value >= Min && value <= Max;
        }

        public static string Format(double percent)
        {
            return percent.ToString("0.##", CultureInfo.InvariantCulture);
        }
    }
}
