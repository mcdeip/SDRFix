using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace SdrBrightness
{
    // Measures a display with a colorimeter: says what's needed, runs the patches, then shows the result to keep or discard.
    sealed class CalibrateWindow : DialogWindow
    {
        const float ToolRowDip = 128, TypeRowDip = 188, MessageRowDip = 248, FooterRowDip = 280;
        const int SettleMs = 500, ProfileSettleMs = 1500;

        // True while patches are being measured: nothing else may change the display then.
        public static bool Measuring { get; private set; }

        public Calibration Result { get; private set; }

        readonly HdrDisplay display;
        readonly Primaries primaries;
        readonly int peakNits, kelvin;
        readonly FlatButton toolButton, typeButton, startButton, closeButton;
        string spotread, screenType;
        PatchWindow patches;
        Meter meter;
        CalibrationSummary before, after;
        bool discard; // chosen with the button that says so

        public CalibrateWindow(HdrDisplay display, Primaries primaries, int peakNits, int kelvin)
            : base(display, "SDRFix calibration", 344, MessageRowDip, FooterRowDip)
        {
            this.display = display;
            this.primaries = primaries;
            this.peakNits = peakNits;
            this.kelvin = kelvin;
            ShowInTaskbar = false;
            Heading = "Calibrate " + display.Name;
            Body = "Measures white, greys and colors with a colorimeter and corrects them to " + kelvin + " K at every " +
                "brightness. It takes about 4 minutes. Have the display on for half an hour first, and dim the room.";
            spotread = Existing(Settings.SpotreadPath);
            screenType = Existing(Settings.GetScreenType(display.ModelId));

            closeButton = AddFooterButton("Cancel", 104, false, null);
            startButton = AddFooterButton("Start", 144, true, closeButton);
            toolButton = AddRowButton("Choose…", ToolRowDip, 104, null);
            typeButton = AddRowButton("", TypeRowDip, 104, null);
            toolButton.Click += delegate { ChooseTool(); };
            typeButton.Click += delegate { ChooseType(); };
            startButton.Click += delegate { Start(); };
            closeButton.Click += delegate
            {
                discard = true;
                Close();
            };
            AcceptButton = startButton;
            CancelButton = closeButton;
            UpdateChoices();
            if (!display.HdrOn)
                SetMessage("HDR is off on " + display.Name + " · turn it on in Display settings", StatusKind.Error);
        }

        static string Existing(string path)
        {
            return File.Exists(path) ? path : null;
        }

        void UpdateChoices()
        {
            typeButton.Text = screenType == null ? "Choose…" : "Clear";
            startButton.Enabled = spotread != null && display.HdrOn;
            Invalidate();
        }

        string Pick(string title, string filter)
        {
            using (var dialog = new OpenFileDialog { Title = title, Filter = filter })
                return dialog.ShowDialog(this) == DialogResult.OK ? dialog.FileName : null;
        }

        void ChooseTool()
        {
            string path = Pick("Where is spotread.exe? It's in ArgyllCMS's bin folder", "spotread.exe|spotread.exe");
            if (path == null)
                return;
            Settings.SpotreadPath = spotread = path;
            UpdateChoices();
        }

        void ChooseType()
        {
            string path = screenType != null ? null : Pick("Correction for this kind of screen", "Meter corrections|*.ccss;*.ccmx");
            if (path == null && screenType == null)
                return;
            screenType = path;
            Settings.SetScreenType(display.ModelId, path);
            UpdateChoices();
        }

        // ---- Measuring ----

        void Start()
        {
            if (after != null)
            {
                DialogResult = DialogResult.OK; // it says "Use it" by now
                return;
            }
            SetMessage("", StatusKind.Info);
            meter = new Meter(spotread, screenType);
            patches = new PatchWindow(display);
            patches.Started += delegate { new Thread(Measure) { IsBackground = true, Name = "Calibration" }.Start(); };
            patches.Cancelled += delegate
            {
                if (Measuring)
                    meter.Cancel(); // Measure puts the display back, then calls Finish
                else
                    Finish(null, null, null);
            };
            patches.Show(this);
            patches.Activate();
        }

        void Measure()
        {
            Measuring = true;
            Calibration found = null;
            Calibrator calibrator = null;
            string error = null;
            int? level = display.GetSdrWhiteLevel();
            string profile = display.GetDefaultProfile();
            var installed = new List<string>();
            // Nobody touches the mouse for minutes, which would turn the display off.
            Native.SetThreadExecutionState(Native.ES_CONTINUOUS | Native.ES_SYSTEM_REQUIRED | Native.ES_DISPLAY_REQUIRED);
            try
            {
                if (level == null || display.SetSdrWhiteLevel(HdrDisplay.LevelFromSlider(Calibrator.Slider), true) != 0)
                    throw new CalibrationException("Couldn't set the SDR brightness");
                calibrator = new Calibrator(peakNits, kelvin, color =>
                {
                    Invoke((Action)delegate { patches.ShowPatch(color); });
                    Thread.Sleep(SettleMs);
                    return meter.Read();
                }, calibration => Install(calibration, installed));
                calibrator.Progress = (done, all) => BeginInvoke((Action)delegate { patches.ShowProgress(done, all); });
                found = calibrator.Run();
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                error = ex.Message;
            }
            finally
            {
                Restore(level, profile, installed);
                if (calibrator != null)
                    SaveReport(calibrator);
                Native.SetThreadExecutionState(Native.ES_CONTINUOUS);
                Measuring = false;
            }
            BeginInvoke((Action)delegate { Finish(found, found != null ? calibrator : null, error); });
        }

        // Puts a correction on the display through a temporary profile without a gamma curve.
        // A new name each time, since Windows only rereads a profile when another one is selected.
        void Install(Calibration calibration, List<string> installed)
        {
            string name = ProfileGenerator.Prefix + display.UnitId + "-CAL" + (installed.Count + 1) + ".icm";
            installed.Add(name);
            ProfileGenerator.WriteHdr(Path.Combine(ProfileLibrary.Directory, name), "SDRFix calibration in progress", primaries, peakNits,
                calibration != null ? Correction.For(calibration, calibration.Kelvin, null) : null);
            int hr = display.SetDefaultProfile(name);
            if (hr != 0)
                throw new CalibrationException("Couldn't select a color profile (0x" + hr.ToString("X8") + ")");
            Thread.Sleep(ProfileSettleMs);
        }

        // Keeps the readings of the last calibration: the color shown and the XYZ measured.
        void SaveReport(Calibrator calibrator)
        {
            try
            {
                File.WriteAllText(Path.Combine(Path.GetTempPath(), "SDRFix calibration " + display.UnitId + ".txt"),
                    display.Name + ", " + peakNits + " nits, " + kelvin + " K, " + DateTime.Now.ToString("s") + "\r\n" + calibrator.Report);
            }
            catch (Exception)
            {
                // Nothing depends on it.
            }
        }

        void Restore(int? level, string profile, List<string> installed)
        {
            if (level != null)
                display.SetSdrWhiteLevel(level.Value, true);
            if (profile != null)
                display.SetDefaultProfile(profile);
            foreach (string name in installed)
            {
                display.RemoveProfile(name);
                try
                {
                    File.Delete(Path.Combine(ProfileLibrary.Directory, name));
                }
                catch (Exception)
                {
                    // Only leaves an unused file behind.
                }
            }
        }

        void Finish(Calibration found, Calibrator calibrator, string error)
        {
            patches.Dispose();
            patches = null;
            Activate();
            if (found == null)
            {
                SetMessage(error ?? "Stopped · nothing was changed", error != null ? StatusKind.Error : StatusKind.Info);
                return;
            }
            Result = found;
            before = calibrator.Before;
            after = calibrator.After;
            Heading = display.Name + " is measured";
            Body = "Average error, before and after. Below 1 is hard to see, and up to 3 is good. " +
                "Your own profiles don't change until you create them in setup.";
            toolButton.Visible = typeButton.Visible = false;
            startButton.Text = "Use it";
            closeButton.Text = "Discard";
            CancelButton = null; // Esc asks first, like the close button in the title bar
            startButton.Focus();
            Invalidate();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (Measuring)
            {
                // The display has to be put back first.
                e.Cancel = true;
                meter.Cancel();
                return;
            }
            if (Result == null || discard || DialogResult == DialogResult.OK || e.CloseReason != CloseReason.UserClosing)
                return;
            DialogResult answer = UnsavedWindow.Ask(this, display, "The new calibration of " + display.Name + " isn't in use yet. " +
                "If you discard it, you have to measure again.", "Use it");
            if (answer == DialogResult.Yes)
                DialogResult = DialogResult.OK;
            else if (answer != DialogResult.No)
                e.Cancel = true;
        }

        protected override bool ProcessDialogKey(Keys keyData)
        {
            if (keyData != Keys.Escape || Result == null)
                return base.ProcessDialogKey(keyData);
            Close();
            return true;
        }

        protected override void PaintRows(Graphics g)
        {
            if (after != null)
            {
                int right = ClientSize.Width - S(Pad);
                DrawRow(g, ToolRowDip, "White", before.Kelvin + " K → " + after.Kelvin + " K · the target is " + kelvin + " K", right);
                DrawRow(g, TypeRowDip, "Error", "Greys " + Change(before.GreyError, after.GreyError) + " · colors " + Change(before.ColorError, after.ColorError), right);
                return;
            }
            DrawRow(g, ToolRowDip, "Measuring tool", spotread ?? "spotread.exe from ArgyllCMS, a free download", toolButton.Left - S(8));
            DrawRow(g, TypeRowDip, "Screen type file", screenType != null ? Path.GetFileName(screenType) : "A .ccss or .ccmx for this panel · more accurate", typeButton.Left - S(8));
        }

        static string Change(double from, double to)
        {
            return from.ToString("0.0", CultureInfo.InvariantCulture) + " → " + to.ToString("0.0", CultureInfo.InvariantCulture);
        }
    }

    // Fills a display with black, and a square in the middle (a tenth of the screen) for the meter to look at.
    sealed class PatchWindow : Form
    {
        public event Action Started, Cancelled;

        readonly Font font;
        Color patch = Color.FromArgb(70, 70, 70);
        string text = "Put the meter flat on the square, then press Space · Esc to cancel";
        bool started;

        public PatchWindow(HdrDisplay display)
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            KeyPreview = true;
            AutoScaleMode = AutoScaleMode.None;
            Text = "SDRFix patches";
            BackColor = Color.Black;
            StartPosition = FormStartPosition.Manual;
            Bounds = display.Screen != null ? display.Screen.Bounds : Screen.PrimaryScreen.Bounds;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            using (var g = Graphics.FromHwnd(IntPtr.Zero))
                font = new Font("Segoe UI", 15 * g.DpiX / 96f, GraphicsUnit.Pixel);
        }

        public void ShowPatch(Color color)
        {
            patch = color;
            Refresh();
        }

        public void ShowProgress(int done, int all)
        {
            text = done + " of " + all + " · Esc to stop";
            Invalidate(TextArea);
        }

        Rectangle TextArea
        {
            get { return new Rectangle(0, ClientSize.Height - 4 * font.Height, ClientSize.Width, 2 * font.Height); }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape)
                Cancelled();
            else if (e.KeyCode == Keys.Space && !started)
            {
                started = true;
                text = "Starting…";
                Cursor.Hide();
                Invalidate();
                Started();
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (e.CloseReason != CloseReason.UserClosing)
                return;
            e.Cancel = true; // Alt+F4
            Cancelled();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Color.Black);
            int side = (int)Math.Sqrt(0.1 * ClientSize.Width * ClientSize.Height);
            using (var brush = new SolidBrush(patch))
                g.FillRectangle(brush, (ClientSize.Width - side) / 2, (ClientSize.Height - side) / 2, side, side);
            // Dim while measuring, so it adds no light of its own.
            TextRenderer.DrawText(g, text, font, TextArea, started ? Color.FromArgb(45, 45, 45) : Color.FromArgb(170, 170, 170), Draw.Centered);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && started)
            {
                started = false;
                Cursor.Show();
            }
            if (disposing)
                font.Dispose();
            base.Dispose(disposing);
        }
    }
}
