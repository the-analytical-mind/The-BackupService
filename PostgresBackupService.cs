using Npgsql;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace SqlServerbackupservice
{
    internal class PostgresBackupService
    {
        private readonly string _pgDumpPath;
        private readonly string _connectionString;
        private readonly string _backupDirectory;
        private readonly string _copyDirectory;
        private readonly string _winRarPath;
        private readonly LoggerDetails _fileLogger;
        private readonly ILogger _logger;

        public PostgresBackupService(
            string pgDumpPath,
            string connectionString,
            string backupDirectory,
            string copyDirectory,
            string winRarPath,
            LoggerDetails fileLogger,
            ILogger logger)
        {
            _pgDumpPath = pgDumpPath;
            _connectionString = connectionString;
            _backupDirectory = backupDirectory;
            _copyDirectory = copyDirectory;
            _winRarPath = winRarPath;
            _fileLogger = fileLogger;
            _logger = logger;
        }

        public void BackupDatabases(string[] databases)
        {
            foreach (var dbName in databases)
            {
                try
                {
                    string timestamp = DateTime.Now.ToString("dd_MM_yyyy_HH-mm");
                    string dumpFileName = $"{dbName}_{timestamp}.backup";
                    string dumpFilePath = Path.Combine(_backupDirectory, dumpFileName);

                    if (!File.Exists(_pgDumpPath))
                    {
                        string msg = $"⚠️ pg_dump not found at {_pgDumpPath}";
                        _fileLogger.SaveErrorLogInFile(msg);
                        _logger.LogWarning(msg);
                        continue;
                    }

                    var builder = new NpgsqlConnectionStringBuilder(_connectionString);

                    Process process = new Process();
                    process.StartInfo.FileName = _pgDumpPath;
                    process.StartInfo.ArgumentList.Add("-h");
                    process.StartInfo.ArgumentList.Add(builder.Host);
                    process.StartInfo.ArgumentList.Add("-p");
                    process.StartInfo.ArgumentList.Add(builder.Port.ToString());
                    process.StartInfo.ArgumentList.Add("-U");
                    process.StartInfo.ArgumentList.Add(builder.Username);
                    process.StartInfo.ArgumentList.Add("-F");
                    process.StartInfo.ArgumentList.Add("c");
                    process.StartInfo.ArgumentList.Add("-b");
                    process.StartInfo.ArgumentList.Add("-v");
                    process.StartInfo.ArgumentList.Add("-f");
                    process.StartInfo.ArgumentList.Add(dumpFilePath);
                    process.StartInfo.ArgumentList.Add("-d");
                    process.StartInfo.ArgumentList.Add(dbName);
                    process.StartInfo.EnvironmentVariables["PGPASSWORD"] = builder.Password;
                    process.StartInfo.CreateNoWindow = true;
                    process.StartInfo.UseShellExecute = false;
                    process.StartInfo.RedirectStandardOutput = true;  // Capture stdout
                    process.StartInfo.RedirectStandardError = true;   // Capture stderr

                    process.Start();

                    string output = process.StandardOutput.ReadToEnd();
                    string error = process.StandardError.ReadToEnd();

                    process.WaitForExit();

                  
                    //if (!string.IsNullOrWhiteSpace(error))
                    //    _fileLogger.SaveErrorLogInFile($"pg_dump error for {dbName}:\n{error}");

                    if (process.ExitCode == 0)
                    {
                        _fileLogger.SaveLogInFile($"✅ PostgreSQL backup completed: {dumpFilePath}");
                        _logger.LogInformation("✅ PostgreSQL backup completed for DB {DbName}", dbName);

                        // Compress after backup
                        string RarFilePath = CompressToRar(dumpFilePath, dbName, timestamp);

                        // Optionally copy to target directory
                        if (!string.IsNullOrWhiteSpace(_copyDirectory) && !string.IsNullOrWhiteSpace(RarFilePath))
                        {
                            if (!Directory.Exists(_copyDirectory))
                                Directory.CreateDirectory(_copyDirectory);

                            string destPath = Path.Combine(_copyDirectory, Path.GetFileName(RarFilePath));
                            File.Copy(RarFilePath, destPath, overwrite: true);
                            _fileLogger.SaveLogInFile($"📤 PostgreSQL backup copied to: {destPath}");
                        }
                        //delete  backup and rar file from source directory
                        if (File.Exists(dumpFilePath))
                        {
                            File.Delete(dumpFilePath);
                            _fileLogger.SaveLogInFile($"🗑️ Deleted local dump file: {dumpFilePath}");
                        }
                        if (File.Exists(RarFilePath))
                        {
                            File.Delete(RarFilePath);
                            _fileLogger.SaveLogInFile($"🗑️ Deleted local RAR file: {RarFilePath}");
                        }

                    }
                    else
                    {
                        string msg = $"❌ PostgreSQL backup failed for {dbName} (ExitCode: {process.ExitCode})";
                        _fileLogger.SaveErrorLogInFile(msg);
                        _logger.LogWarning(msg);
                    }
                }
                catch (Exception ex)
                {
                    string err = $"❌ Error backing up PostgreSQL database {dbName}: {ex.Message}";
                    _fileLogger.SaveErrorLogInFile(err);
                    _logger.LogError(ex, err);
                }
            }
        }


        private string CompressToRar(string filePath, string dbName, string timestamp)
        {
            try
            {
                string rarFileName = $"{dbName}_{timestamp}.rar";
                string rarFilePath = Path.Combine(_backupDirectory, rarFileName);

                var process = new Process();
                process.StartInfo.FileName = _winRarPath;
                process.StartInfo.Arguments = $"a -ep1 \"{rarFilePath}\" \"{filePath}\"";
                process.StartInfo.CreateNoWindow = true;
                process.StartInfo.UseShellExecute = false;

                process.Start();
                process.WaitForExit();

                if (process.ExitCode == 0)
                {
                    _fileLogger.SaveLogInFile($"📦 PostgreSQL backup compressed: {rarFilePath}");
                    _logger.LogInformation("📦 PostgreSQL backup compressed: {File}", rarFilePath);
                }
                else
                {
                    _fileLogger.SaveErrorLogInFile($"❌ Compression failed for {filePath}");
                }
                return rarFilePath;
            }
            catch (Exception ex)
            {
                _fileLogger.SaveErrorLogInFile($"❌ Error compressing PostgreSQL backup: {ex.Message}");
                return "";
            }
        }
    }
}
