using System.Collections;
using System.Linq;
using System.Reflection;
using Hkmp.Logging;

// HKMP finds the class that logs by skipping everything in its own logging namespace, so this has to be in there
namespace Hkmp.Logging.BossParty {
    /// <summary>
    /// HKMP writes a line to the disk for nearly everything that an enemy does, and looks through the call stack for each.
    /// In rooms with many enemies that is thousands of lines at once, which stops the game for a moment. This leaves them out
    /// and keeps everything else, which is enough to find problems.
    /// </summary>
    internal sealed class QuietLogger(ILogger inner) : BaseLogger {
        private static readonly string[] Noise = ["Entity ", "Created hooked action", "Received entity network data", "Sending that entity", "Processing ", "Adding ", "Part '"];

        public static bool Install() {
            var field = typeof(BaseLogger).Assembly.GetType("Hkmp.Logging.Logger")?.GetField("Loggers", BindingFlags.Static | BindingFlags.NonPublic);
            if (field?.GetValue(null) is not IList loggers) return false;
            for (var i = 0; i < loggers.Count; i++) if (loggers[i] is ILogger logger and not QuietLogger) loggers[i] = new QuietLogger(logger);
            return loggers.Count > 0;
        }

        public override void Info(string message) {
            foreach (var start in Noise) if (message.StartsWith(start, System.StringComparison.Ordinal)) return;
            inner.Info(message);
        }
        public override void Fine(string message) => inner.Fine(message);
        public override void Debug(string message) => inner.Debug(message);
        public override void Warn(string message) => inner.Warn(message);
        public override void Error(string message) => inner.Error(message);
    }
}
