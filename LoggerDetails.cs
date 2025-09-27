using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace SqlServerbackupservice
{
    internal class LoggerDetails
    {
        private string _LogFolderPath = "C:\\ProgramData\\SqlBackUpService";
        public LoggerDetails()
        {
            if (!Directory.Exists(_LogFolderPath))
            {
                Directory.CreateDirectory(_LogFolderPath);
            }
        }


        internal void SaveLogInFile(string Message,bool IsDatelog = true)
        {
            try
            {
                string LogFilePath = Path.Combine(_LogFolderPath, "LogFile.txt");
                StreamWriter sw = new StreamWriter(LogFilePath, true, Encoding.UTF8);
                if(IsDatelog)
                {
                    sw.WriteLine($"{DateTime.Now:dd-MM-yyyy HH:mm:ss} -- {Message}");
                }
                else
                {
                    sw.WriteLine($"{Message}");
                }
               
                sw.Close();
            }
            catch (Exception ex)
            {
                SaveErrorLogInFile(ex.Message);
            }
        }
        internal void SaveErrorLogInFile(string Message)
        {
            try
            {
                string ErrorLogFilePath = Path.Combine(_LogFolderPath, "ErrorLog.txt");
                StreamWriter sw = new StreamWriter(ErrorLogFilePath, true, Encoding.UTF8);
                sw.WriteLine($"{DateTime.Now:dd-MM-yyyy HH:mm:ss} -- {Message}");
                sw.Close();
            }
            catch (Exception ex)
            {
                
            }
        }
    }
}
