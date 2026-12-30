using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace SdrBrightness
{
    // Creates setup's profile sets for a display: pick the gamma to start with, enter its peak brightness and,
    // if wanted, another white temperature, a white balance and a measured calibration.
    sealed class SetupWindow : DialogWindow
    {
        const float GammaRowDip = 128, PeakRowDip = 188, KelvinRowDip = 248, WhiteRowDip = 308, CalibrationRowDip = 368;
        const float InfoDip = 428, MessageRowDip = 450, FooterRowDip = 480, HeightDip = 544;
        const float ColorDip = 62, ColorGapDip = 6;

        // A text box with a border drawn around it, optionally with a letter in front.
        sealed class Field
        {
            public TextBox Box;
            public Rectangle Bounds;
            public string Letter;
        }

        public event Action<string> ProfilesCreated; // the gamma to switch to

        readonly HdrDisplay display;
        readonly Primaries primaries;
        readonly SegmentPicker picker;
        readonly Field peakField, kelvinField;
        readonly Field[] colorFields; // red, green, blue
        readonly FlatButton calibrateButton, removeButton, createButton, closeButton;
        Calibration calibration; // saved once the profiles are created with it
        bool unsaved; // measured in this window, and no profiles created since

        public SetupWindow(HdrDisplay display, string gamma, int peakNits, bool firstRun)
            : base(display, "SDRFix setup", HeightDip, MessageRowDip, FooterRowDip)
        {
            this.display = display;
            primaries = display != null ? Primaries.ForDisplay(display.DevicePath) : Primaries.Srgb();
            calibration = display != null ? Settings.GetCalibration(display.UnitId) : null;
            Heading = "Set up gamma profiles";
            Body = "Creates a profile for every slider step (0, 5 … 100) in gamma 2.2 and 2.4, each correcting " +
                "SDR apps to a pure power curve at that step's brightness, plus a plain HDR profile for HDR content.";

            int w = ClientSize.Width;
            picker = new SegmentPicker(theme, scale, ProfileGenerator.Gammas)
            {
                Font = labelFont,
                Value = gamma,
                BackColor = theme.Background,
                Bounds = new Rectangle(w - S(Pad + 110), S(GammaRowDip), S(110), S(40)),
            };
            Controls.Add(picker);

            peakField = AddField(new Rectangle(w - S(Pad + 36 + 92), S(PeakRowDip + 4), S(92), S(32)), null,
                peakNits.ToString(CultureInfo.InvariantCulture), false);
            kelvinField = AddField(new Rectangle(w - S(Pad + 36 + 92), S(KelvinRowDip + 4), S(92), S(32)), null,
                (display != null ? Settings.GetKelvin(display.UnitId) : WhitePoint.Standard).ToString(CultureInfo.InvariantCulture), false);

            WhiteBalance white = (display != null ? Settings.GetWhiteBalance(display.UnitId) : null)
                ?? new WhiteBalance(WhiteBalance.Max, WhiteBalance.Max, WhiteBalance.Max);
            double[] colors = { white.Red, white.Green, white.Blue };
            colorFields = new Field[3];
            for (int i = 0; i < 3; i++)
            {
                float right = Pad + (2 - i) * (ColorDip + ColorGapDip);
                colorFields[i] = AddField(new Rectangle(w - S(right + ColorDip), S(WhiteRowDip + 4), S(ColorDip), S(32)),
                    "RGB".Substring(i, 1), WhiteBalance.Format(colors[i]), true);
            }

            calibrateButton = AddRowButton("Calibrate…", CalibrationRowDip, 104, null);
            removeButton = AddRowButton("Remove", CalibrationRowDip, 84, calibrateButton);
            calibrateButton.Click += delegate { Calibrate(); };
            removeButton.Click += delegate
            {
                calibration = null;
                unsaved = false;
                calibrateButton.Focus();
                UpdateCalibration();
                SetMessage("Create profiles to go without the calibration", StatusKind.Info);
            };
            closeButton = AddFooterButton(firstRun ? "Not now" : "Cancel", 104, false, null);
            createButton = AddFooterButton("Create profiles", 144, true, closeButton);
            createButton.Click += delegate
            {
                if (Create())
                    Close();
            };
            closeButton.Click += delegate { Close(); };
            AcceptButton = createButton;
            CancelButton = closeButton;
            UpdateCalibration();
            ActiveControl = peakField.Box;
            peakField.Box.SelectAll();

            if (display == null)
            {
                createButton.Enabled = calibrateButton.Enabled = false;
                SetMessage("No display found", StatusKind.Error);
            }
            else if (!display.HdrSupported)
                SetMessage(display.Name + " doesn't report HDR support", StatusKind.Warning);
            else if (!primaries.FromEdid)
                SetMessage("Couldn't read the display's EDID · using sRGB primaries", StatusKind.Warning);
        }

        IEnumerable<Field> Fields
        {
            get
            {
                yield return peakField;
                yield return kelvinField;
                foreach (Field field in colorFields)
                    yield return field;
            }
        }

        Field AddField(Rectangle bounds, string letter, string text, bool decimals)
        {
            var box = new TextBox
            {
                BorderStyle = BorderStyle.None,
                Font = labelFont,
                Text = text,
                TextAlign = HorizontalAlignment.Right,
                MaxLength = 5,
                BackColor = theme.ControlFill,
                ForeColor = theme.Text,
            };
            int left = S(letter == null ? 10 : 18), right = S(letter == null ? 10 : 5);
            box.Bounds = new Rectangle(bounds.X + left, bounds.Y + (bounds.Height - box.PreferredHeight) / 2 + 1,
                bounds.Width - left - right, box.PreferredHeight);
            var field = new Field { Box = box, Bounds = bounds, Letter = letter };
            box.KeyPress += (s, e) => e.Handled = !char.IsDigit(e.KeyChar) && !char.IsControl(e.KeyChar)
                && !(decimals && (e.KeyChar == '.' || e.KeyChar == ','));
            box.TextChanged += delegate
            {
                if (MessageKind == StatusKind.Error)
                    SetMessage("", StatusKind.Info);
            };
            box.GotFocus += delegate { UpdateField(field); };
            box.LostFocus += delegate { UpdateField(field); };
            Controls.Add(box);
            return field;
        }

        void UpdateField(Field field)
        {
            field.Box.BackColor = field.Box.Focused ? theme.InputFocused : theme.ControlFill;
            Invalidate(Rectangle.Inflate(field.Bounds, S(2), S(2)));
        }

        void Reject(Field field, string text)
        {
            SetMessage(text, StatusKind.Error);
            field.Box.Focus();
            field.Box.SelectAll();
        }

        // The number in a field, or 0 after saying what it should be.
        int ReadNumber(Field field, int min, int max, string what)
        {
            int value;
            if (int.TryParse(field.Box.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out value) && value >= min && value <= max)
                return value;
            Reject(field, "Enter a " + what);
            return 0;
        }

        int ReadPeak()
        {
            return ReadNumber(peakField, 100, 10000, "peak brightness from 100 to 10000 nits");
        }

        int ReadKelvin()
        {
            return ReadNumber(kelvinField, WhitePoint.Min, WhitePoint.Max, "white temperature from " + WhitePoint.Min + " to " + WhitePoint.Max + " K");
        }

        void UpdateCalibration()
        {
            removeButton.Visible = calibration != null;
            calibrateButton.Text = calibration != null ? "Redo…" : "Calibrate…";
            Invalidate();
        }

        void Calibrate()
        {
            int peak = ReadPeak(), kelvin = peak == 0 ? 0 : ReadKelvin();
            if (kelvin == 0)
                return;
            using (var window = new CalibrateWindow(display, primaries, peak, kelvin))
            {
                if (window.ShowDialog(this) != DialogResult.OK)
                    return;
                calibration = window.Result;
                unsaved = true;
            }
            UpdateCalibration();
            createButton.Focus();
            SetMessage("Calibration ready · create profiles to use it", StatusKind.Success);
        }

        // False after saying what went wrong.
        bool Create()
        {
            int peak = ReadPeak(), kelvin = peak == 0 ? 0 : ReadKelvin();
            if (kelvin == 0)
                return false;
            var colors = new double[3];
            for (int i = 0; i < 3; i++)
                if (!WhiteBalance.TryParsePercent(colorFields[i].Box.Text, out colors[i]))
                {
                    Reject(colorFields[i], "Enter a white balance from " + WhiteBalance.Min + " to " + WhiteBalance.Max + " percent");
                    return false;
                }
            var white = new WhiteBalance(colors[0], colors[1], colors[2]);
            if (white.IsNeutral)
                white = null;

            SetMessage("Creating profiles…", StatusKind.Busy);
            Update();
            Cursor = Cursors.WaitCursor;
            try
            {
                // A correction is for this one display, so it gets profiles of its own.
                Correction correction = Correction.For(calibration, kelvin, white);
                ProfileGenerator.CreateAll(ProfileLibrary.Directory, correction != null ? display.UnitId : display.ModelId,
                    display.Name, primaries, peak, correction);
                Settings.SetCalibration(display.UnitId, calibration);
                Settings.SetKelvin(display.UnitId, kelvin);
                Settings.SetWhiteBalance(display.UnitId, white);
                unsaved = false;
            }
            catch (Exception ex)
            {
                SetMessage(ex.Message, StatusKind.Error);
                return false;
            }
            finally
            {
                ProfileLibrary.Invalidate();
                Cursor = Cursors.Default;
            }

            var handler = ProfilesCreated;
            if (handler != null)
                handler(picker.Value);
            return true;
        }

        // Asks first when a new calibration would be lost. False to stay open.
        public bool MayClose()
        {
            Form top = this;
            for (Form next = top; next != null; next = top.OwnedForms.FirstOrDefault(f => f.Visible))
                top = next;
            var measured = top as CalibrateWindow;
            if (top is UnsavedWindow || measured != null && measured.Result != null)
            {
                top.Activate(); // it's asking already
                return false;
            }
            if (!unsaved)
                return true;
            top.Activate();
            switch (UnsavedWindow.Ask(top, display, "The new calibration of " + display.Name + " isn't saved until you create profiles. " +
                "If you discard it, you have to measure again.", "Create profiles"))
            {
                case DialogResult.Yes:
                    return Create();
                case DialogResult.No:
                    unsaved = false;
                    return true;
                default:
                    return false;
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            // Windows shutting down or Task Manager don't wait for an answer.
            if (e.CloseReason == CloseReason.UserClosing && !MayClose())
                e.Cancel = true;
        }

        protected override void PaintRows(Graphics g)
        {
            int x = S(Pad), textW = ClientSize.Width - S(2 * Pad), right = ClientSize.Width - S(Pad + 140);
            DrawRow(g, GammaRowDip, "Gamma", "2.2 for a lit room, 2.4 for a dark one", right);
            DrawRow(g, PeakRowDip, "Peak brightness", "Your display's max HDR nits · min is 0", right);
            DrawRow(g, KelvinRowDip, "White temperature", WhitePoint.Standard + " K is standard · lower is warmer", right);
            DrawRow(g, WhiteRowDip, "White balance", "This display only, in percent · 100 is off", colorFields[0].Bounds.X - S(8));
            DrawRow(g, CalibrationRowDip, "Calibration", calibration == null ? "Correct white and colors with a colorimeter"
                : "Measured " + calibration.Date.ToString("d MMM yyyy", CultureInfo.InvariantCulture) + " for " + calibration.Kelvin + " K",
                (calibration == null ? calibrateButton : removeButton).Left - S(8));

            foreach (Field field in Fields)
                DrawField(g, field);
            DrawUnit(g, peakField, "nits");
            DrawUnit(g, kelvinField, "K");

            string info = display == null ? "No display"
                : display.Name + " · " + (primaries.FromEdid ? "color primaries from EDID" : "sRGB primaries") +
                  " · " + ProfileGenerator.Gammas.Length * ((BrightnessPopup.Max - BrightnessPopup.Min) / BrightnessPopup.Step + 1) +
                  " gamma profiles + 1 HDR";
            TextRenderer.DrawText(g, info, smallFont, new Rectangle(x, S(InfoDip), textW, S(18)), theme.Tertiary,
                Line | TextFormatFlags.EndEllipsis);
        }

        void DrawUnit(Graphics g, Field field, string unit)
        {
            Rectangle r = field.Bounds;
            TextRenderer.DrawText(g, unit, labelFont, new Rectangle(r.Right + S(8), r.Y, S(36), r.Height), theme.Secondary, Line);
        }

        void DrawField(Graphics g, Field field)
        {
            Rectangle r = field.Bounds;
            bool focused = field.Box.Focused;
            Draw.FillRoundRect(g, focused ? theme.InputFocused : theme.ControlFill, theme.ControlBorder, r, 4 * scale, Math.Max(1f, scale));
            using (var brush = new SolidBrush(focused ? theme.Accent : theme.Tertiary))
            {
                int lineH = focused ? S(2) : Math.Max(1, S(1));
                g.FillRectangle(brush, r.X + S(3), r.Bottom - lineH, r.Width - S(6), lineH);
            }
            if (field.Letter != null)
                TextRenderer.DrawText(g, field.Letter, smallFont, new Rectangle(r.X + S(7), r.Y, S(12), r.Height), theme.Secondary, Line);
        }
    }
}
