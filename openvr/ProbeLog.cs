using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;

namespace ProteusVR.OpenVrProbe
{
    internal sealed class ProbeLog : IDisposable
    {
        private readonly StreamWriter file;
        private readonly object fileLock = new object();
        private readonly Stopwatch elapsed = Stopwatch.StartNew();

        internal ProbeLog(string fileName)
        {
            file = new StreamWriter(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, fileName), false) { AutoFlush = true };
        }

        internal void Write(string format, params object[] args)
        {
            Console.WriteLine(WriteFile(format, args));
        }

        internal string WriteFile(string format, params object[] args)
        {
            string line = string.Format(CultureInfo.InvariantCulture, "{0:O} +{1:F1} ms | {2}",
                DateTimeOffset.Now, elapsed.Elapsed.TotalMilliseconds,
                string.Format(CultureInfo.InvariantCulture, format, args));
            lock (fileLock)
                file.WriteLine(line);
            return line;
        }

        internal T Call<T>(string step, Func<T> action, Func<T, string> describe = null)
        {
            Write("START {0}", step);
            long started = Stopwatch.GetTimestamp();
            T result;
            try { result = action(); }
            catch (Exception error)
            {
                Write("ERROR {0} after {1:F1} ms | {2}: {3}", step, MillisecondsSince(started),
                    error.GetType().Name, error.Message);
                throw;
            }
            Write("END {0} in {1:F1} ms | {2}", step, MillisecondsSince(started),
                describe == null ? (object)result ?? "(null)" : describe(result));
            return result;
        }

        internal void Call(string step, Action action)
        {
            Call(step, () => { action(); return "returned"; });
        }

        private static double MillisecondsSince(long started)
        {
            return (Stopwatch.GetTimestamp() - started) * 1000.0 / Stopwatch.Frequency;
        }

        public void Dispose()
        {
            lock (fileLock)
                file.Dispose();
        }
    }
}
