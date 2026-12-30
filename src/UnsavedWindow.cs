using System.Drawing;
using System.Windows.Forms;

namespace SdrBrightness
{
    // Asks what to do with a calibration that would be lost: measuring it again takes minutes.
    sealed class UnsavedWindow : DialogWindow
    {
        const float FooterRowDip = 124;

        UnsavedWindow(HdrDisplay display, string body, string keep)
            : base(display, "SDRFix calibration", 188, FooterRowDip - 24, FooterRowDip)
        {
            ShowInTaskbar = false;
            Heading = "Keep the calibration?";
            Body = body;

            FlatButton back = AddFooterButton("Go back", 104, false, null);
            FlatButton discard = AddFooterButton("Discard", 104, false, back);
            FlatButton keepButton = AddFooterButton(keep, 144, true, discard);
            keepButton.Click += delegate { DialogResult = DialogResult.Yes; };
            discard.Click += delegate { DialogResult = DialogResult.No; };
            back.Click += delegate { DialogResult = DialogResult.Cancel; };
            AcceptButton = keepButton;
            CancelButton = back;
            ActiveControl = keepButton;
        }

        // Yes to keep it, No to discard it, Cancel to go back.
        public static DialogResult Ask(Form owner, HdrDisplay display, string body, string keep)
        {
            using (var window = new UnsavedWindow(display, body, keep))
                return window.ShowDialog(owner);
        }

        protected override void PaintRows(Graphics g)
        {
        }
    }
}
