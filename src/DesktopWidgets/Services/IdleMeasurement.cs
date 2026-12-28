using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.Serialization;
using System.Windows.Threading;
using DesktopWidgets.Core;

namespace DesktopWidgets.Services
{
    [DataContract]
    internal sealed class IdleResult
    {
        [DataMember] public DateTime Utc { get; set; }
        [DataMember] public double Seconds { get; set; }
        [DataMember] public int Widgets { get; set; }
        [DataMember] public bool Hidden { get; set; }
        [DataMember] public bool BatterySaver { get; set; }
        [DataMember] public double CpuPercent { get; set; }
        [DataMember] public long MeanWorkingSet { get; set; }
        [DataMember] public long PeakWorkingSet { get; set; }
    }

    // Only enabled by the user. Let the settings window close, then sample once per 5 seconds.
    internal sealed class IdleMeasurement : IDisposable
    {
        private readonly DispatcherTimer timer = new DispatcherTimer(DispatcherPriority.Background);
        private readonly string file;
        private long start, sum, peak;
        private TimeSpan initialCpu;
        private int samples;
        private IdleResult result;
        internal IdleResult Last { get; private set; }
        internal bool Running => timer.IsEnabled;
        internal event Action Finished;
        internal event Action<Exception> Failed;

        internal IdleMeasurement(string directory)
        {
            file = Path.Combine(directory, "idle.json");
            timer.Tick += Tick;
            if (File.Exists(file))
            {
                try { Last = JsonFiles.Read<IdleResult>(file, r =>
                    Validation.Require(r.Seconds > 0 && r.MeanWorkingSet >= 0, "測定値が不正です。")); }
                catch (Exception ex) when (ex is IOException || ex is InvalidDataException ||
                    ex is UnauthorizedAccessException) { Last = null; }
            }
        }

        internal void Begin(int widgets, bool hidden, bool battery)
        {
            timer.Stop();
            samples = 0;
            sum = peak = 0;
            result = new IdleResult { Widgets = widgets, Hidden = hidden, BatterySaver = battery };
            timer.Interval = TimeSpan.FromSeconds(10);
            timer.Start();
        }

        private void Tick(object sender, EventArgs args)
        {
            try
            {
                using (var process = Process.GetCurrentProcess())
                {
                    if (samples == 0)
                    {
                        start = Stopwatch.GetTimestamp();
                        initialCpu = process.TotalProcessorTime;
                        timer.Interval = TimeSpan.FromSeconds(5);
                    }
                    long workingSet = process.WorkingSet64;
                    sum += workingSet;
                    peak = Math.Max(peak, workingSet);
                    if (++samples < 13) return;
                    timer.Stop();
                    result.Seconds = (Stopwatch.GetTimestamp() - start) / (double)Stopwatch.Frequency;
                    result.Utc = DateTime.UtcNow;
                    result.MeanWorkingSet = sum / samples;
                    result.PeakWorkingSet = peak;
                    result.CpuPercent = (process.TotalProcessorTime - initialCpu).TotalSeconds * 100 /
                        result.Seconds / Environment.ProcessorCount;
                }
                Last = result;
                JsonFiles.Write(file, Last, false);
            }
            catch (Exception ex)
            {
                timer.Stop();
                Failed?.Invoke(ex);
                return;
            }
            Finished?.Invoke();
        }

        internal void Cancel() => timer.Stop();
        public void Dispose() { timer.Stop(); timer.Tick -= Tick; }
    }
}
