using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows.Forms;

namespace SdrBrightness
{
    sealed class ApplyRequest
    {
        public HdrDisplay Display;
        public int Value;
        public bool Final;    // also switch the color profile; otherwise brightness only (while sliding)
        public bool Hdr;      // the HDR content profile instead of the one for Value
        public string Gamma;  // which of setup's sets to use
        public bool Reload;   // the profile files were just rewritten: make Windows read them again
        public int Seq;
    }

    sealed class ApplyResult
    {
        public string DevicePath; // which display
        public int Value;
        public bool Hdr;          // whether the HDR content profile was asked for
        public string ActiveProfile;
        public string Error;
        public int Seq;
    }

    // Talks to Windows on a background thread so the slider never stalls.
    // Requests that pile up for a display while one is running collapse into its newest.
    sealed class Applier
    {
        readonly Control ui;
        readonly object gate = new object();
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        readonly ManualResetEvent idle = new ManualResetEvent(true);
        readonly List<ApplyRequest> pending = new List<ApplyRequest>(); // at most one per display, oldest first

        public event Action<ApplyResult> Applied;

        public Applier(Control ui)
        {
            this.ui = ui;
            new Thread(Run) { IsBackground = true, Name = "Applier" }.Start();
        }

        public void Submit(ApplyRequest request)
        {
            lock (gate)
            {
                // A newer request replaces an unstarted one for the same display, but must not lose its reload.
                int i = pending.FindIndex(p => p.Display.DevicePath == request.Display.DevicePath);
                if (i >= 0)
                {
                    if (pending[i].Final && !request.Final)
                    {
                        // Brightness alone mustn't cancel a waiting profile change: that one takes the new value.
                        pending[i].Value = request.Value;
                        return;
                    }
                    if (pending[i].Reload)
                        request.Reload = true;
                    pending.RemoveAt(i);
                }
                pending.Add(request);
                idle.Reset();
            }
            wake.Set();
        }

        // Before exiting: a display must not be left halfway through a profile change.
        public void Finish(int ms)
        {
            idle.WaitOne(ms);
        }

        void Run()
        {
            while (true)
            {
                ApplyRequest request;
                lock (gate)
                {
                    request = pending.Count > 0 ? pending[0] : null;
                    if (request != null)
                        pending.RemoveAt(0);
                    else
                        idle.Set();
                }
                if (request == null)
                {
                    wake.WaitOne();
                    continue;
                }

                ApplyResult result;
                try
                {
                    result = Apply(request);
                }
                catch (Exception ex)
                {
                    result = request.Final ? new ApplyResult { Value = request.Value, Hdr = request.Hdr, Error = ex.Message, Seq = request.Seq } : null;
                }
                if (result != null)
                    result.DevicePath = request.Display.DevicePath;
                if (result == null)
                    continue;

                try
                {
                    ui.BeginInvoke((Action)delegate
                    {
                        var handler = Applied;
                        if (handler != null)
                            handler(result);
                    });
                }
                catch (InvalidOperationException)
                {
                    // Shutting down.
                }

                // Setup's new profiles are in use now, so the old ones can go.
                if (request.Reload && result.Error == null)
                    try
                    {
                        HdrDisplay.DeleteOldProfiles(request.Display.ModelId);
                    }
                    catch (Exception)
                    {
                        // They only take up space.
                    }
            }
        }

        static ApplyResult Apply(ApplyRequest r)
        {
            int err = r.Display.SetSdrWhiteLevel(HdrDisplay.LevelFromSlider(r.Value), r.Final);
            if (!r.Final)
                return null;

            var result = new ApplyResult { Value = r.Value, Hdr = r.Hdr, Seq = r.Seq };
            if (err != 0)
                result.Error = "Couldn't set brightness (error " + err + ")";

            string set = r.Display.ProfileSet;
            ColorProfile profile = r.Hdr ? ProfileLibrary.HdrFor(set) : ProfileLibrary.Find(set, r.Gamma, r.Value);
            string active = r.Display.GetDefaultProfile();
            bool selected = profile != null && string.Equals(active, profile.FileName, StringComparison.OrdinalIgnoreCase);
            // Re-selecting the active profile only makes Windows reload it, which is wanted only after a rewrite.
            if (profile != null && (!selected || r.Reload))
            {
                if (selected)
                {
                    // Windows rereads a profile when it's selected, not when it's already the default.
                    ColorProfile other = r.Hdr ? ProfileLibrary.Find(set, r.Gamma, r.Value)
                        : ProfileLibrary.Find(set, r.Gamma == ProfileGenerator.Gammas[0] ? ProfileGenerator.Gammas[1] : ProfileGenerator.Gammas[0], r.Value);
                    if (other == null || other == profile)
                        other = ProfileLibrary.HdrFor(set);
                    if (other != null && other != profile)
                        r.Display.SetDefaultProfile(other.FileName);
                }
                int hr = r.Display.SetDefaultProfile(profile.FileName);
                if (hr != 0 && result.Error == null)
                    result.Error = "Couldn't select " + profile.FileName + " (0x" + hr.ToString("X8") + ")";
                active = r.Display.GetDefaultProfile();
            }
            result.ActiveProfile = active;
            return result;
        }
    }
}
