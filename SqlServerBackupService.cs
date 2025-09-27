using Microsoft.Data.SqlClient;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace SqlServerbackupservice
{
    internal class SqlServerBackupService
    {
        private readonly string _connectionString;
        private readonly string _backupDirectory;
        private readonly string _copyDirectory;
        private readonly string _winRarPath;
        private readonly LoggerDetails _fileLogger;
        private readonly ILogger _logger;
        private readonly int _dbDelaySeconds;

        public SqlServerBackupService(
            string connectionString,
            string backupDirectory,
            string copyDirectory,
            string winRarPath,
            LoggerDetails fileLogger,
            ILogger logger,
            int dbDelaySeconds = 10)
        {
            _connectionString = connectionString;
            _backupDirectory = backupDirectory;
            _copyDirectory = copyDirectory;
            _winRarPath = winRarPath;
            _fileLogger = fileLogger;
            _logger = logger;
            _dbDelaySeconds = dbDelaySeconds;
        }

        public void BackupDatabases(string[] databases)
        {
            foreach (var dbName in databases)
            {
                try
                {
                    string timestamp = DateTime.Now.ToString("dd_MM_yyyy_HH-mm");
                    string bakFileName = $"{dbName}_{timestamp}.bak";
                    string bakFilePath = Path.Combine(_backupDirectory, bakFileName);

                    string sql = $@"
BACKUP DATABASE [{dbName}] 
TO DISK = N'{bakFilePath}' 
WITH FORMAT, INIT, NAME = 'Scheduled Backup of {dbName}'";

                    using var connection = new SqlConnection(_connectionString);
                    using var command = new SqlCommand(sql, connection);

                    connection.Open();
                    command.ExecuteNonQuery();
                    connection.Close();

                    _fileLogger.SaveLogInFile($"✅ SQL Server backup completed: {bakFilePath}");
                    _logger.LogInformation("✅ SQL Server backup completed for DB {DbName}", dbName);

                    string RarFilePath = string.Empty;
                    // Compress to RAR if path is valid
                    if (!string.IsNullOrWhiteSpace(_winRarPath))
                    {
                        RarFilePath = CompressToRar(bakFilePath, dbName, timestamp);
                    }

                    // Optionally copy to target directory
                    if (!string.IsNullOrWhiteSpace(_copyDirectory) && !string.IsNullOrWhiteSpace(RarFilePath))
                    {
                        if (!Directory.Exists(_copyDirectory))
                            Directory.CreateDirectory(_copyDirectory);

                        string destPath = Path.Combine(_copyDirectory, Path.GetFileName(RarFilePath));
                        File.Copy(RarFilePath, destPath, overwrite: true);
                        _fileLogger.SaveLogInFile($"📤 SQL Server backup copied to: {destPath}");
                    }

                    //delete  backup and rar file from source directory
                    if (File.Exists(bakFilePath))
                    {
                        File.Delete(bakFilePath);
                        _fileLogger.SaveLogInFile($"🗑️ Deleted local bak file: {bakFilePath}");
                    }
                    if (File.Exists(RarFilePath))
                    {
                        File.Delete(RarFilePath);
                        _fileLogger.SaveLogInFile($"🗑️ Deleted local RAR file: {RarFilePath}");
                    }
                }
                catch (Exception ex)
                {
                    string err = $"❌ SQL Server backup failed for {dbName}: {ex.Message}";
                    _fileLogger.SaveErrorLogInFile(err);
                    _logger.LogError(ex, err);
                }

                // Delay before next DB backup
                if (dbName != databases.Last())
                {
                    _logger.LogInformation("⏳ Waiting {DelaySeconds}s before next database...", _dbDelaySeconds);
                    Thread.Sleep(_dbDelaySeconds * 1000);
                }
            }
        }

        private string CompressToRar(string filePath, string dbName, string timestamp)
        {
            try
            {
                string rarFileName = $"{dbName}_{timestamp}.rar";
                string rarFilePath = Path.Combine(_backupDirectory, rarFileName);

                if (!File.Exists(_winRarPath))
                {
                    string msg = $"⚠️ WinRAR not found at {_winRarPath}";
                    _fileLogger.SaveErrorLogInFile(msg);
                    _logger.LogWarning(msg);
                    return "";
                }

                var process = new Process();
                process.StartInfo.FileName = _winRarPath;
                process.StartInfo.Arguments = $"a -ep1 \"{rarFilePath}\" \"{filePath}\"";
                process.StartInfo.CreateNoWindow = true;
                process.StartInfo.UseShellExecute = false;

                process.Start();
                process.WaitForExit();

                if (process.ExitCode == 0)
                {
                    _fileLogger.SaveLogInFile($"📦 SQL Server backup compressed: {rarFilePath}");
                    _logger.LogInformation("📦 SQL Server backup compressed: {File}", rarFilePath);
                }
                else
                {
                    _fileLogger.SaveErrorLogInFile($"❌ RAR compression failed for {filePath}");
                    _logger.LogWarning("❌ RAR compression failed for {File}", filePath);
                }
                return rarFilePath;
            }
            catch (Exception ex)
            {
                _fileLogger.SaveErrorLogInFile($"❌ Error compressing SQL Server backup: {ex.Message}");
                _logger.LogError(ex, $"❌ Error compressing SQL Server backup: {filePath}");
                return "";
            }
        }
    }
}