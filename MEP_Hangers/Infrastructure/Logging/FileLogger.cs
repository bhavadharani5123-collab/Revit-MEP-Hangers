using System.IO;

namespace MEP_Hangers.Infrastructure.Logging
{
    public interface ILogger
    {
        void LogInfo(string message);
        void LogWarning(string message);
        void LogError(string message, Exception? ex = null);
    }

    public class FileLogger : ILogger
    {
        private readonly string _logFilePath;
        private readonly object _lockObj = new();

        public FileLogger(string? customPath = null)
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string folder = Path.Combine(appData, "MEP_Hangers", "Logs");
            Directory.CreateDirectory(folder);
            _logFilePath = customPath ?? Path.Combine(folder, $"MEP_Hangers_{DateTime.Now:yyyyMMdd}.log");
        }

        public void LogInfo(string message) => Write("INFO", message);
        public void LogWarning(string message) => Write("WARN", message);
        public void LogError(string message, Exception? ex = null)
        {
            string msg = ex != null ? $"{message} | Exception: {ex.Message}\n{ex.StackTrace}" : message;
            Write("ERROR", msg);
        }

        private void Write(string level, string message)
        {
            lock (_lockObj)
            {
                try
                {
                    string line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [{level}] {message}";
                    File.AppendAllText(_logFilePath, line + Environment.NewLine);
                }
                catch
                {
                    // Ignore logger file exceptions
                }
            }
        }
    }
}
