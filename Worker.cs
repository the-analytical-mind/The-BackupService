using Microsoft.Data.SqlClient;
using System.IO;

namespace SqlServerbackupservice
{
    public class Worker : BackgroundService
    {
        private readonly ILogger<Worker> _logger;
        private readonly IConfiguration _config;
        private Timer? _timer;

        private TimeSpan _scheduledTime;
        private string _connectionString = "";
        private string[] _databases = [];
        private string _backupDirectory = "";
        private string _copyTargetDirectory = "";
        private string _winrarPath = "";
        private Timer? _backupTimer;
        private Timer? _countdownTimer;
        private TimeSpan _timeToGo;
        private DateTime _nextRunTime;
        private readonly LoggerDetails _fileLogger = new();
        private string[] _fileDirectories = [];
        private int _FolderCompressionDelaySeconds = 10; // Delay between folder compressions
        private int _DBBackupDelaySeconds = 10; // Delay between folder compressions
        private string[] _pgDatabases = [];
        private PostgresBackupService _pgBackupService;
        private SqlServerBackupService _sqlBackupService;



        private DateTime _lastFolderBackupDate = DateTime.MinValue;

        public Worker(ILogger<Worker> logger, IConfiguration config)
        {
            _logger = logger;
            _config = config;


            // Read config values
            _connectionString = _config.GetConnectionString("SqlConnection")!;
            _databases = _config.GetSection("BackupSettings:Databases").Get<string[]>() ?? [];
            _backupDirectory = _config["BackupSettings:BackupDirectory"]!;
            _copyTargetDirectory = _config["BackupSettings:CopyTargetDirectory"] ?? "";
            _scheduledTime = TimeSpan.Parse(_config["BackupSettings:ScheduledTime"]!);
            _winrarPath = _config["BackupSettings:WinRarPath"]!;
            _FolderCompressionDelaySeconds = int.Parse(_config["BackupSettings:FolderCompressionDelaySeconds"] ?? "10");
            _DBBackupDelaySeconds = int.Parse(_config["BackupSettings:DBBackupDelaySeconds"] ?? "10");
            _pgDatabases = _config.GetSection("BackupSettings:PgDatabases").Get<string[]>() ?? [];

            _pgBackupService = new PostgresBackupService(
                pgDumpPath: _config["BackupSettings:PgDumpPath"]!,
                connectionString: _config.GetConnectionString("PgsqlConnection")!,
                backupDirectory: _backupDirectory,
                copyDirectory: _copyTargetDirectory,
                winRarPath: _winrarPath,
                fileLogger: _fileLogger,
                logger: _logger);

            _sqlBackupService = new SqlServerBackupService(
                connectionString: _connectionString,
                backupDirectory: _backupDirectory,
                copyDirectory: _copyTargetDirectory,
                winRarPath: _winrarPath,
                fileLogger: _fileLogger,
                logger: _logger,
                dbDelaySeconds: _DBBackupDelaySeconds);



        }

        protected override Task ExecuteAsync(CancellationToken stoppingToken)
        {
            ScheduleBackup();
            return Task.CompletedTask;
        }

        private void ScheduleBackup()
        {
            DateTime now = DateTime.Now;
            _nextRunTime = now.Date + _scheduledTime;

            if (now > _nextRunTime)
                _nextRunTime = _nextRunTime.AddDays(1);

            _timeToGo = _nextRunTime - now;

            _logger.LogInformation($"⏰ Backup scheduled to run at {_nextRunTime:dd-MM-yyyy HH:mm:ss} ({_timeToGo.TotalMinutes:F1} minutes from now)");

            _backupTimer = new Timer(DoBackup, null, _timeToGo, Timeout.InfiniteTimeSpan);
            _countdownTimer = new Timer(LogCountdown, null, TimeSpan.Zero, TimeSpan.FromSeconds(1)); // ← 10s interval is more typical
        }
        private void DoBackup(object? state)
        {
            _countdownTimer?.Dispose(); // Stop the countdown timer
            string DbNames = string.Join(", ", _databases);
            string initMsg = $"🚀 Starting backup for sql server databases: {DbNames}";
            _fileLogger.SaveLogInFile(initMsg);
            _logger.LogInformation(initMsg);
            _sqlBackupService.BackupDatabases(_databases);

            string PGDbNames = string.Join(", ", _pgDatabases);
            string pgInitMsg = $"🚀 Starting PostgreSQL backup for databases: {PGDbNames}";
            _logger.LogInformation(pgInitMsg);
            _fileLogger.SaveLogInFile(pgInitMsg);
            _pgBackupService.BackupDatabases(_pgDatabases);



            //  Wailt For 2 Minutes Before Starting Folder Compression
            _logger.LogInformation("⏳ Waiting 2 minutes before starting folder compression...");
            Task.Delay(TimeSpan.FromMinutes(2)).Wait();



            if (_lastFolderBackupDate.Date == DateTime.Now.Date)
            {
                _logger.LogInformation("📂 Folder backup already done today. Skipping...");
            }

            string today = DateTime.Now.DayOfWeek.ToString();
            var folderScheduleSection = _config.GetSection("BackupSettings:FolderBackupSchedule");
            string[] todayFolders = folderScheduleSection.GetSection(today).Get<string[]>() ?? [];

            if (todayFolders.Length > 0)
            {
                _fileDirectories = todayFolders;
                CompressFoldersToRar();
                _lastFolderBackupDate = DateTime.Now.Date;
            }
            else
            {
                _logger.LogInformation($"📂 Today ({today}) is not a scheduled folder backup day. Skipping...");
                _fileLogger.SaveLogInFile($"📂 Today ({today}) is not a scheduled folder backup day. Skipping...");
            }


            _fileLogger.SaveLogInFile("-------------------------------------------------------------------------------------------------------------------------------" +
                "--------------------------------------",false);
            // Schedule next run
            ScheduleBackup();
        }



        private void CompressToRar(string bakFilePath, string dbName, string timestamp)
        {
            try
            {
                string rarFileName = $"{dbName}_{timestamp}.rar";
                string rarFilePath = Path.Combine(_backupDirectory, rarFileName);

                if (!File.Exists(_winrarPath))
                {
                    string msg = "⚠️ WinRAR not found at specified path.";
                    _fileLogger.SaveErrorLogInFile(msg); // 🔽
                    _logger.LogWarning(msg);
                    return;
                }

                var process = new System.Diagnostics.Process();
                process.StartInfo.FileName = _winrarPath;
                process.StartInfo.Arguments = $"a -ep1 -inul \"{rarFilePath}\" \"{bakFilePath}\"";
                process.StartInfo.CreateNoWindow = true;
                process.StartInfo.UseShellExecute = false;
                process.Start();
                process.WaitForExit();

                if (process.ExitCode == 0)
                {
                    _fileLogger.SaveLogInFile($"📦 [{dbName}] RAR file created at: {rarFilePath}"); // 🔽
                    _logger.LogInformation($"📦 Successfully compressed to RAR: {rarFilePath}");

                    if (!string.IsNullOrWhiteSpace(_copyTargetDirectory))
                    {
                        try
                        {
                            if (!Directory.Exists(_copyTargetDirectory))
                                Directory.CreateDirectory(_copyTargetDirectory);

                            string destinationPath = Path.Combine(_copyTargetDirectory, Path.GetFileName(rarFilePath));
                            File.Copy(rarFilePath, destinationPath, overwrite: true);

                            _fileLogger.SaveLogInFile($"📤 [{dbName}] RAR file copied to: {destinationPath}"); // 🔽
                            _logger.LogInformation("📤 RAR file copied to: {Destination}", destinationPath);
                        }
                        catch (Exception copyEx)
                        {
                            string err = $"❌ Failed to copy RAR file for {dbName}: {copyEx.Message}";
                            _fileLogger.SaveErrorLogInFile(err); // 🔽
                            _logger.LogError(copyEx, err);
                        }
                    }
                    else
                    {
                        string msg = $"⚠️ Copy target directory not set. Skipping copy for {dbName}";
                        _fileLogger.SaveLogInFile(msg); // 🔽
                        _logger.LogWarning(msg);
                    }
                }
                else
                {
                    string msg = $"⚠️ RAR compression failed for: {bakFilePath}";
                    _fileLogger.SaveErrorLogInFile(msg); // 🔽
                    _logger.LogWarning(msg);
                }
            }
            catch (Exception ex)
            {
                string err = $"❌ Error compressing .bak to .rar for {dbName}: {ex.Message}";
                _fileLogger.SaveErrorLogInFile(err); // 🔽
                _logger.LogError(ex, err);
            }
        }

        private void CompressFoldersToRar()
        {
            if (!File.Exists(_winrarPath))
            {
                string msg = "⚠️ WinRAR not found at specified path.";
                _fileLogger.SaveErrorLogInFile(msg);
                _logger.LogWarning(msg);
                return;
            }

            foreach (var folder in _fileDirectories)
            {
                try
                {
                    if (!Directory.Exists(folder))
                    {
                        string msg = $"⚠️ Skipping non-existent directory: {folder}";
                        _fileLogger.SaveErrorLogInFile(msg);
                        _logger.LogWarning(msg);
                        continue;
                    }

                    // 📅 Use timestamp per folder compression
                    string timestamp = DateTime.Now.ToString("dd_MM_yyyy_HH-mm");
                    string folderName = new DirectoryInfo(folder).Name;
                    string rarFileName = $"{folderName}_{timestamp}.rar";
                    string rarOutputPath = Path.Combine(_copyTargetDirectory, rarFileName);

                    var process = new System.Diagnostics.Process();
                    process.StartInfo.FileName = _winrarPath; // rar.exe path
                    process.StartInfo.Arguments = $"a -ep1 -r \"{rarOutputPath}\" \"{folder}\\*.*\"";
                    process.StartInfo.CreateNoWindow = true;
                    process.StartInfo.UseShellExecute = false;


                    _logger.LogInformation("🛠 Compressing: {Folder} → {RarPath}", folder, rarOutputPath);
                    _fileLogger.SaveLogInFile($"🛠 Compressing: {folder} → {rarOutputPath}");
                    process.Start();
                    process.WaitForExit();

                    if (process.ExitCode == 0)
                    {
                        _fileLogger.SaveLogInFile($"📦 Folder compressed: {folder} → {rarOutputPath}");
                        _logger.LogInformation("📦 Folder compressed: {Folder} → {Output}", folder, rarOutputPath);

                    }
                    else
                    {
                        string msg = $"❌ Compression failed for folder: {folder} (ExitCode: {process.ExitCode})";
                        _fileLogger.SaveErrorLogInFile(msg);
                        _logger.LogWarning(msg);
                    }
                }
                catch (Exception ex)
                {
                    string err = $"❌ Error compressing folder {folder}: {ex.Message}";
                    _fileLogger.SaveErrorLogInFile(err);
                    _logger.LogError(ex, err);
                }

               if(folder!=_fileDirectories.Last())
                {
                    _logger.LogInformation("⏳ Waiting {DelaySeconds} seconds before next folder...", _FolderCompressionDelaySeconds);
                    Thread.Sleep(TimeSpan.FromSeconds(_FolderCompressionDelaySeconds)); 
                }
            }
        }






        private void LogCountdown(object? state)
        {
            _timeToGo -= TimeSpan.FromSeconds(1);

            if (_timeToGo.TotalSeconds <= 0)
            {
                _countdownTimer?.Dispose();
                Console.WriteLine();  // Move to next line after finishing
                return;
            }

            string remaining = _timeToGo.ToString(@"hh\:mm\:ss");
            Console.Write($"\r⏳ Backup scheduled at {_nextRunTime:dd-MM-yyyy HH:mm:ss}, will run in {remaining} ....");
        }
        public override void Dispose()
        {
            _backupTimer?.Dispose();
            _countdownTimer?.Dispose();
            base.Dispose();
        }

    }
}
