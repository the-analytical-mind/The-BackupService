using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace SqlServerbackupservice
{
    internal class CopyService
    {
        private readonly string _copyDirectory;
        private readonly int _maxFiles;
        private readonly LoggerDetails _fileLogger;
        private readonly ILogger _logger;

        public CopyService(string copyDirectory, LoggerDetails fileLogger, ILogger logger, int maxFiles = 5)
        {
            _copyDirectory = copyDirectory;
            _fileLogger = fileLogger;
            _logger = logger;
            _maxFiles = maxFiles;

            if (!Directory.Exists(_copyDirectory))
                Directory.CreateDirectory(_copyDirectory);
        }

        /// <summary>
        /// Copy a file to the copy directory and keep only the last N files with matching prefix
        /// </summary>
        public void CopyFile(string sourceFile, string baseFileName)
        {
            try
            {
                if (!File.Exists(sourceFile))
                {
                    string msg = $"⚠️ Source file not found: {sourceFile}";
                    _fileLogger.SaveErrorLogInFile(msg);
                    _logger.LogWarning(msg);
                    return;
                }

                string fileName = Path.GetFileName(sourceFile);
                string destPath = Path.Combine(_copyDirectory, fileName);

                File.Copy(sourceFile, destPath, overwrite: true);

                string successMsg = $"📤 Copied backup to {destPath}";
                _fileLogger.SaveLogInFile(successMsg);
                _logger.LogInformation(successMsg);

                // Cleanup old files for this baseFileName
                CleanupOldFiles(baseFileName);
            }
            catch (Exception ex)
            {
                string err = $"❌ Error copying file {sourceFile}: {ex.Message}";
                _fileLogger.SaveErrorLogInFile(err);
                _logger.LogError(ex, err);
            }
        }

        /// <summary>
        /// Keep only the most recent N files with matching prefix + timestamp pattern
        /// </summary>
        private void CleanupOldFiles(string baseFileName)
        {
            try
            {
                // Regex: Match files like "MyDb_24_09_2025_17-10.backup"
                string pattern = $@"^{Regex.Escape(baseFileName)}_\d{{2}}_\d{{2}}_\d{{4}}_\d{{2}}-\d{{2}}";

                var files = Directory.GetFiles(_copyDirectory)
                                     .Where(f => Regex.IsMatch(Path.GetFileNameWithoutExtension(f), pattern))
                                     .OrderByDescending(f => File.GetCreationTime(f))
                                     .ToList();

                if (files.Count > _maxFiles)
                {
                    var oldFiles = files.Skip(_maxFiles).ToList();
                    foreach (var oldFile in oldFiles)
                    {
                        File.Delete(oldFile);
                        _fileLogger.SaveLogInFile($"🗑 Deleted old copy: {oldFile}");
                        _logger.LogInformation("🗑 Deleted old copy: {OldFile}", oldFile);
                    }
                }
            }
            catch (Exception ex)
            {
                string err = $"❌ Error cleaning up old files in {_copyDirectory}: {ex.Message}";
                _fileLogger.SaveErrorLogInFile(err);
                _logger.LogError(ex, err);
            }
        }
    }
}
