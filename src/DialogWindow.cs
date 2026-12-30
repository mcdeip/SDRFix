using System;
using System.Drawing;
using System.Windows.Forms;

namespace SdrBrightness
{
    // The look setup's windows share: a title, some text, labelled rows, a message line and a footer with buttons.
    abstract class DialogWindow : Form
    {
        protected const float WidthDip = 460, Pad = 24, BodyDip = 58;
        protected const TextFormatFlags Line = TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter;

        protected readonly Theme theme = Theme.Current();
        protected readonly float scale;
        protected readonly Font titleFont, bodyFont, labelFont, smallFont, glyphFont;
        readonly float messageDip, footerDip;
        readonly Icon appIcon;
        string message = "";
        StatusKind messageKind;

        protected string Heading, Body;

        protected DialogWindow(HdrDisplay display, string title, float heightDip, float messageDip, float footerDip)
        {
            this.messageDip = messageDip;
            this.footerDip = footerDip;
            using (var g = Graphics.FromHwnd(IntPtr.Zero))
                scale = g.DpiX / 96f;

            Text = title;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = false;
            AutoScaleMode = AutoScaleMode.None;
            try
            {
                Icon = appIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            }
            catch (Exception)
            {
            }
            BackColor = theme.Background;
            ForeColor = theme.Text;
            ClientSize = new Size(S(WidthDip), S(heightDip));
            CenterOn(display);
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);

            titleFont = new Font("Segoe UI Semibold", 20 * scale, GraphicsUnit.Pixel);
            bodyFont = new Font("Segoe UI", 13 * scale, GraphicsUnit.Pixel);
            labelFont = new Font("Segoe UI", 14 * scale, GraphicsUnit.Pixel);
            smallFont = new Font("Segoe UI", 12 * scale, GraphicsUnit.Pixel);
            glyphFont = new Font(Theme.IconFont, 12 * scale, GraphicsUnit.Pixel);
        }

        // On the display it's about: with two of one model, that's what tells them apart.
        void CenterOn(HdrDisplay display)
        {
            StartPosition = FormStartPosition.CenterScreen;
            if (display == null || display.Screen == null)
                return;
            Rectangle area = display.Screen.WorkingArea;
            StartPosition = FormStartPosition.Manual;
            Location = new Point(area.X + (area.Width - Width) / 2, area.Y + (area.Height - Height) / 2);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            int dark = theme.Dark ? 1 : 0;
            Native.DwmSetWindowAttribute(Handle, Native.DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
        }

        protected int S(float dip)
        {
            return (int)Math.Round(dip * scale);
        }

        protected StatusKind MessageKind
        {
            get { return messageKind; }
        }

        protected void SetMessage(string text, StatusKind kind)
        {
            message = text;
            messageKind = kind;
            Invalidate(new Rectangle(0, S(messageDip), ClientSize.Width, S(20)));
        }

        // A footer button, left of `next` or at the right edge.
        protected FlatButton AddFooterButton(string text, float widthDip, bool primary, Control next)
        {
            int footer = S(footerDip), height = S(36);
            int right = next != null ? next.Left - S(4) : ClientSize.Width - S(Pad - 2);
            var button = new FlatButton(theme, scale)
            {
                Text = text,
                Primary = primary,
                Font = bodyFont,
                BackColor = theme.Footer,
                Bounds = new Rectangle(right - S(widthDip), footer + (ClientSize.Height - footer - height) / 2, S(widthDip), height),
            };
            Controls.Add(button);
            return button;
        }

        // A button at the right end of a row, or left of `next`.
        protected FlatButton AddRowButton(string text, float rowDip, float widthDip, Control next)
        {
            int right = next != null ? next.Left - S(4) : ClientSize.Width - S(Pad - 2);
            var button = new FlatButton(theme, scale)
            {
                Text = text,
                Font = bodyFont,
                BackColor = theme.Background,
                Bounds = new Rectangle(right - S(widthDip), S(rowDip + 2), S(widthDip), S(36)),
            };
            Controls.Add(button);
            return button;
        }

        protected abstract void PaintRows(Graphics g);

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            int w = ClientSize.Width, x = S(Pad), textW = w - S(2 * Pad);
            g.Clear(theme.Background);

            TextRenderer.DrawText(g, Heading, titleFont, new Rectangle(x, S(20), textW, S(30)), theme.Text, Line);
            TextRenderer.DrawText(g, Body, bodyFont, new Rectangle(x, S(BodyDip), textW, S(60)), theme.Secondary,
                TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
            PaintRows(g);
            DrawMessage(g, new Rectangle(x, S(messageDip), textW, S(20)));

            int footer = S(footerDip);
            using (var brush = new SolidBrush(theme.Footer))
                g.FillRectangle(brush, 0, footer, w, ClientSize.Height - footer);
            using (var divider = new Pen(theme.Divider))
                g.DrawLine(divider, 0, footer, w, footer);
        }

        // A label with a hint under it, up to `right` (in pixels).
        protected void DrawRow(Graphics g, float rowDip, string label, string hint, int right)
        {
            int top = S(rowDip), width = right - S(Pad);
            TextRenderer.DrawText(g, label, labelFont, new Rectangle(S(Pad), top + S(1), width, S(20)), theme.Text, Line | TextFormatFlags.EndEllipsis);
            TextRenderer.DrawText(g, hint, smallFont, new Rectangle(S(Pad), top + S(21), width, S(18)), theme.Secondary, Line | TextFormatFlags.EndEllipsis);
        }

        void DrawMessage(Graphics g, Rectangle r)
        {
            if (string.IsNullOrEmpty(message))
                return;
            string glyph = Theme.GlyphSync;
            Color color = theme.Secondary;
            if (messageKind == StatusKind.Error)
            {
                glyph = Theme.GlyphError;
                color = theme.Error;
            }
            else if (messageKind == StatusKind.Warning)
            {
                glyph = Theme.GlyphWarning;
                color = theme.Warning;
            }
            else if (messageKind == StatusKind.Success)
                glyph = Theme.GlyphCheck;
            TextRenderer.DrawText(g, glyph, glyphFont, new Rectangle(r.X, r.Y, S(16), r.Height), color, Line);
            TextRenderer.DrawText(g, message, smallFont, new Rectangle(r.X + S(20), r.Y, r.Width - S(20), r.Height), color,
                Line | TextFormatFlags.EndEllipsis);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                foreach (var font in new[] { titleFont, bodyFont, labelFont, smallFont, glyphFont })
                    font.Dispose();
            base.Dispose(disposing);
            if (disposing && appIcon != null)
                appIcon.Dispose();
        }
    }
}
