using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace SdrBrightness
{
    // Reads a colorimeter through spotread, the command-line tool from ArgyllCMS (argyllcms.com), which is free,
    // supports most meters, and isn't part of SDRFix: the user downloads it and says where it is.
    sealed class Meter
    {
        const int TimeoutMs = 60000, MaxFailures = 5;

        readonly string spotread, screenType;
        readonly object gate = new object();
        Process running;
        bool cancelled;

        // screenType: a .ccss or .ccmx file that tunes the meter to the panel, or null.
        public Meter(string spotread, string screenType)
        {
            this.spotread = spotread;
            this.screenType = screenType;
        }

        // From another thread: ends the reading in progress and refuses new ones.
        public void Cancel()
        {
            lock (gate)
            {
                cancelled = true;
                Kill(running);
            }
        }

        // The XYZ of what's under the meter, in nits.
        public double[] Read()
        {
            string output = Run();
            double[] xyz = Parse(output);
            if (xyz == null)
                xyz = Parse(output = Run()); // a misread now and then is normal
            if (xyz == null)
                throw new CalibrationException(Explain(output));
            return xyz;
        }

        static double[] Parse(string output)
        {
            Match m = Regex.Match(output, @"XYZ:\s+(-?[\d.]+)\s+(-?[\d.]+)\s+(-?[\d.]+)");
            return m.Success ? Enumerable.Range(1, 3).Select(i => double.Parse(m.Groups[i].Value, CultureInfo.InvariantCulture)).ToArray() : null;
        }

        static string Explain(string output)
        {
            if (output.IndexOf("wrong position", StringComparison.OrdinalIgnoreCase) >= 0)
                return "The meter's cover is over its lens · swing it away";
            if (output.IndexOf("communication problem", StringComparison.OrdinalIgnoreCase) >= 0 || output.IndexOf("port", StringComparison.OrdinalIgnoreCase) >= 0)
                return "No meter found · plug it in and close other meter software";
            string[] lines = output.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToArray();
            string last = lines.LastOrDefault(l => l.IndexOf("failed", StringComparison.OrdinalIgnoreCase) >= 0) ?? lines.LastOrDefault();
            return "The meter gave no reading" + (last == null ? "" : " · " + last);
        }

        // One reading per run: measure light (-e), report XYZ (-x), then exit (-O).
        string Run()
        {
            var info = new ProcessStartInfo(spotread, "-e -x -O" + (string.IsNullOrEmpty(screenType) ? "" : " -X \"" + screenType + "\""))
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = Path.GetDirectoryName(spotread),
            };
            info.EnvironmentVariables["ARGYLL_NOT_INTERACTIVE"] = "1"; // read lines, not key presses
            var output = new StringBuilder();
            int failures = 0;
            DataReceivedEventHandler collect = (s, e) =>
            {
                string line = e.Data ?? "";
                lock (output)
                {
                    if (failures >= MaxFailures)
                        return;
                    output.AppendLine(line);
                    // spotread tries again by itself, without end and many times a second. That helps after a
                    // misread, but a cover over the lens needs the user.
                    if (line.IndexOf("read failed", StringComparison.OrdinalIgnoreCase) < 0)
                        return;
                    failures = line.IndexOf("wrong position", StringComparison.OrdinalIgnoreCase) >= 0 ? MaxFailures : failures + 1;
                    if (failures < MaxFailures)
                        return;
                }
                Kill((Process)s);
            };
            using (var process = new Process { StartInfo = info })
            {
                process.OutputDataReceived += collect;
                process.ErrorDataReceived += collect;
                lock (gate)
                {
                    if (cancelled)
                        throw new OperationCanceledException();
                    process.Start();
                    running = process;
                }
                try
                {
                    process.BeginOutputReadLine();
                    process.BeginErrorReadLine();
                    process.StandardInput.Close();
                    if (process.WaitForExit(TimeoutMs))
                        process.WaitForExit(); // for the rest of its output
                    else
                        Kill(process);
                }
                finally
                {
                    lock (gate)
                        running = null;
                }
            }
            lock (gate)
                if (cancelled)
                    throw new OperationCanceledException();
            lock (output)
                return output.ToString();
        }

        static void Kill(Process process)
        {
            try
            {
                if (process != null)
                    process.Kill();
            }
            catch (Exception)
            {
                // Already gone.
            }
        }
    }
}
