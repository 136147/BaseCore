using System;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace LogHelper
{
    /// <summary>
    /// 日志帮助（文件队列 = 兜底落点）
    /// </summary>
    /// <remarks>
    /// <para>
    /// 只在<b>没有</b>接入结构化日志时才会真正写文件。宿主调了
    /// <c>AddBaseCoreLogging()</c>（Serilog）之后，<see cref="LogSink.Handler"/> 有值，
    /// 所有 <c>LogSave*</c> 调用都会转成一个带级别、带异常、带分类的结构化事件，
    /// 不再产生 <c>Data/**/*.txt</c>。
    /// </para>
    /// <para>
    /// 保留文件队列的理由：只引用 <c>BaseCore.Dependencies</c> 的控制台工具、自检程序、
    /// 或没装 Serilog 的消费方仍然要能落日志；另外结构化日志自身写失败时（<see cref="LogSink.TryWrite"/>
    /// 返回 <c>false</c>）这里仍是最后一道兜底。两类日志的内容模板一致，老日志文件可以照着读。
    /// </para>
    /// </remarks>
    public abstract class LogSaveHelper
    {
        private static bool isStart = false;

        #region 方法

        /// <summary>
        /// 性能记录
        /// </summary>
        /// <param name="mathodName"></param>
        /// <param name="times"></param>
        public static async Task LogSaveRecordPerformanceAsync(string mathodName, long times)
        {
            Write(LogType.RecordPerformance, mathodName, times + "毫秒");
            await Task.Delay(1);
        }

        /// <summary>
        /// 性能记录
        /// </summary>
        /// <param name="mathodName"></param>
        /// <param name="times"></param>
        public static void LogSaveRecordPerformance(string mathodName, long times)
            => Write(LogType.RecordPerformance, mathodName, times + "毫秒");

        /// <summary>
        /// DEBUG记录
        /// </summary>
        /// <param name="debugMathod"></param>
        /// <param name="msg"></param>
        public static async Task LogSaveDebugAsync(string debugMathod, string msg = "")
        {
            Write(LogType.DEBUGLog, debugMathod, msg);
            await Task.Delay(1);
        }

        /// <summary>
        /// DEBUG记录
        /// </summary>
        /// <param name="debugMathod"></param>
        /// <param name="msg"></param>
        public static void LogSaveDebug(string debugMathod, string msg = "")
            => Write(LogType.DEBUGLog, debugMathod, msg);

        /// <summary>
        /// JS记录
        /// </summary>
        /// <param name="debugMathod"></param>
        /// <param name="msg"></param>
        public static async Task LogSaveJSLogAsync(string debugMathod, string msg = "")
        {
            Write(LogType.JSLog, debugMathod, msg);
            await Task.Delay(1);
        }

        /// <summary>
        /// JS记录
        /// </summary>
        /// <param name="debugMathod"></param>
        /// <param name="msg"></param>
        public static void LogSaveJSLog(string debugMathod, string msg = "")
            => Write(LogType.JSLog, debugMathod, msg);

        /// <summary>
        /// 错误记录
        /// </summary>
        /// <param name="ex"></param>
        /// <param name="msg2"></param>
        public static async Task LogSaveErrorAsync(Exception ex, string msg2 = "")
        {
            Write(LogType.ErrorLog, ex.Message + msg2, ex.ToString(), ex);
            await Task.Delay(1);
        }

        /// <summary>
        /// 错误记录
        /// </summary>
        /// <param name="ex"></param>
        /// <param name="msg2"></param>
        public static void LogSaveError(Exception ex, string msg2 = "")
            => Write(LogType.ErrorLog, ex.Message + msg2, ex.ToString(), ex);

        /// <summary>
        /// 错误记录
        /// </summary>
        /// <param name="msg1"></param>
        /// <param name="msg2"></param>
        /// <returns></returns>
        public static async Task LogSaveErrorAsync(string msg1, string msg2 = "")
        {
            Write(LogType.ErrorLog, msg1, msg2);
            await Task.Delay(1);
        }

        /// <summary>
        /// 错误记录
        /// </summary>
        /// <param name="msg1"></param>
        /// <param name="msg2"></param>
        public static void LogSaveError(string msg1, string msg2 = "")
            => Write(LogType.ErrorLog, msg1, msg2);

        /// <summary>
        /// 超时记录
        /// </summary>
        /// <param name="msg1"></param>
        /// <param name="msg2"></param>
        public static async Task LogSaveTimeOutAsync(string msg1, string msg2 = "")
        {
            Write(LogType.TimeOutLog, msg1, msg2);
            await Task.Delay(1);
        }

        /// <summary>
        /// 超时记录
        /// </summary>
        /// <param name="msg1"></param>
        /// <param name="msg2"></param>
        public static void LogSaveTimeOut(string msg1, string msg2 = "")
            => Write(LogType.TimeOutLog, msg1, msg2);

        /// <summary>
        /// 数据记录
        /// </summary>
        /// <param name="fiedName"></param>
        /// <param name="value"></param>
        public static async Task LogSysDataAsync(string fiedName, string value)
        {
            Write(LogType.SysData, fiedName, value);
            await Task.Delay(1);
        }

        /// <summary>
        /// 数据记录
        /// </summary>
        /// <param name="fiedName"></param>
        /// <param name="value"></param>
        public static void LogSysData(string fiedName, string value)
            => Write(LogType.SysData, fiedName, value);

        /// <summary>
        /// 定时检测记录
        /// </summary>
        /// <param name="debugMathod"></param>
        /// <param name="msg"></param>
        public static async Task LogSaveTestNetAsync(string debugMathod, string msg = "")
        {
            Write(LogType.TestNetLog, debugMathod, msg);
            await Task.Delay(1);
        }

        /// <summary>
        /// 定时检测记录
        /// </summary>
        /// <param name="debugMathod"></param>
        /// <param name="msg"></param>
        public static void LogSaveTestNet(string debugMathod, string msg = "")
            => Write(LogType.TestNetLog, debugMathod, msg);

        /// <summary>
        /// 离线日志保存不删除的
        /// </summary>
        /// <param name="msg1"></param>
        /// <param name="msg2"></param>
        public static async Task LogSaveOfflineDataAsync(string msg1, string msg2 = "")
        {
            Write(LogType.OfflineLog, msg1, msg2);
            await Task.Delay(1);
        }

        /// <summary>
        /// 离线日志保存不删除的
        /// </summary>
        /// <param name="msg1"></param>
        /// <param name="msg2"></param>
        public static void LogSaveOfflineData(string msg1, string msg2 = "")
            => Write(LogType.OfflineLog, msg1, msg2);

        /// <summary>
        /// 统一落点：先交结构化日志，没接管才进文件队列
        /// </summary>
        private static void Write(LogType type, string arg0, string arg1, Exception? exception = null)
        {
            var logs = new Logs
            {
                FileName = GetFileName(type),
                Msg = string.Format(GetTxtTemplate(type), arg0, arg1),
                Category = GetCategory(type),
                Level = GetLevel(type),
                Exception = exception
            };

            LogSave(logs);
        }

        private static void LogSave(Logs logs)
        {
            // 1) 接了结构化日志（AddBaseCoreLogging）→ 只下发，不写文件
            if (LogSink.TryWrite(logs.Category, logs.Level, logs.Msg, logs.Exception))
            {
                return;
            }

            // 2) 兜底：原来的文件队列
            InsertQueueLog(logs);

            if (!isStart)
            {
                StartWriteLog();
            }
        }

        private static string GetCategory(LogType logType) => logType switch
        {
            LogType.RecordPerformance => "性能",
            LogType.ErrorLog => "错误",
            LogType.DEBUGLog => "调试",
            LogType.SysData => "系统数据",
            LogType.TimeOutLog => "超时",
            LogType.JSLog => "JS",
            LogType.TestNetLog => "网络检测",
            LogType.OfflineLog => "离线",
            _ => "默认"
        };

        private static LogSinkLevel GetLevel(LogType logType) => logType switch
        {
            LogType.ErrorLog => LogSinkLevel.Error,
            LogType.TimeOutLog => LogSinkLevel.Warning,
            LogType.DEBUGLog => LogSinkLevel.Debug,
            LogType.RecordPerformance => LogSinkLevel.Information,
            _ => LogSinkLevel.Information
        };

        private static string GetFileName(LogType logType)
        {
            string result = string.Empty;

            string filePath = Path.Combine(System.AppDomain.CurrentDomain.BaseDirectory, @"Data");
            string fileName = DateTime.Now.ToString("yyyyMMdd") + ".txt";
            switch (logType)
            {
                case LogType.RecordPerformance:
                    result = @"RecordPerformance";
                    fileName = @"RecordPerformance-" + fileName;
                    break;
                case LogType.ErrorLog:
                    result = @"ErrorLog";
                    fileName = @"ErrorLog-" + fileName;
                    break;
                case LogType.DEBUGLog:
                    result = @"DEBUGLog";
                    fileName = @"DEBUGLog-" + fileName;
                    break;
                case LogType.SysData:
                    result = @"SysData";
                    fileName = @"SysData-" + fileName;
                    break;
                case LogType.TimeOutLog:
                    result = @"TimeOutLog";
                    fileName = @"TimeOutLog-" + fileName;
                    break;
                case LogType.JSLog:
                    result = @"JSLog";
                    fileName = @"JSLog-" + fileName;
                    break;
                case LogType.TestNetLog:
                    result = @"TestNetLog";
                    fileName = @"TestNetLog-" + fileName;
                    break;
                case LogType.OfflineLog:
                    result = @"OfflineLog";
                    fileName = @"OfflineLog-" + fileName;
                    break;
                default:
                    result = @"DefultLog";
                    fileName = @"DefultLog-" + fileName;
                    break;

            }

            result = Path.Combine(filePath, result);

            CheckDir(result);

            result = Path.Combine(result, fileName);

            return result;
        }

        private static void CheckDir(string path)
        {
            if (!Directory.Exists(path))
            {
                Directory.CreateDirectory(path);
            }
        }
        #endregion

        #region 日志模板

        private static string GetTxtTemplate(LogType logType)
        {
            string result = string.Empty;

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("****************************日志文本****************************");
            sb.AppendLine("【出现时间】:" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss:ffff"));

            switch (logType)
            {
                case LogType.RecordPerformance:

                    sb.AppendLine("【测试方法】:{0}");
                    sb.AppendLine("【耗时】:{1}");
                    break;
                case LogType.ErrorLog:
                    sb.AppendLine("【异常信息】:{0}");
                    sb.AppendLine("【附加信息】:{1}");
                    break;
                case LogType.DEBUGLog:
                    sb.AppendLine("【调试方法】:{0}");
                    sb.AppendLine("【调试信息】:{1}");
                    break;
                case LogType.SysData:
                    sb.AppendLine("【属性名称】:{0}");
                    sb.AppendLine("【属性值】:{1}");
                    break;
                case LogType.TimeOutLog:
                    sb.AppendLine("【超时名称】:{0}");
                    sb.AppendLine("【超时信息】:{1}");
                    break;
                case LogType.JSLog:
                    sb.AppendLine("【JS记录1】:{0}");
                    sb.AppendLine("【JS记录2】:{1}");
                    break;
                case LogType.TestNetLog:
                    sb.AppendLine("【TestNetLog记录1】:{0}");
                    sb.AppendLine("【TestNetLog记录2】:{1}");
                    break;
                default:
                    sb.AppendLine("【记录1】:{0}");
                    sb.AppendLine("【记录2】:{1}");
                    break;
            }

            sb.AppendLine("***************************************************************");
            result = sb.ToString();
            return result;
        }

        #endregion

        #region 日志队列

        private static ConcurrentQueue<Logs> QueueLog = new();

        private static System.Threading.CancellationTokenSource _cancellationTokenSource = new();

        private static void InsertQueueLog(Logs log)
        {
            QueueLog.Enqueue(log);
        }

        private static void StartWriteLog()
        {
            if (isStart)
            {
                return;
            }
            isStart = true;
            _cancellationTokenSource = new System.Threading.CancellationTokenSource();
            Task.Factory.StartNew(async () =>
            {
                try
                {
                    _cancellationTokenSource = new System.Threading.CancellationTokenSource();
                    while (true && !_cancellationTokenSource.Token.IsCancellationRequested)
                    {
                        try
                        {
                            if (QueueLog.TryDequeue(out Logs? logs))
                            {
                                if (logs != null)
                                {
                                    //写日志
                                    WriteTxt(logs.FileName, logs.Msg);
                                }
                            }
                            else
                            {
                                break;
                            }
                        }
                        catch (Exception)
                        {
                        }
                        await Task.Delay(10 * 2);
                    }

                    isStart = false;
                }
                catch (Exception)
                {
                }

            }, _cancellationTokenSource.Token);
        }

        /// <summary>
        /// 停用日志
        /// </summary>
        private static void StopWriteLog()
        {
            try
            {
                _cancellationTokenSource.Cancel(true);
            }
            catch (Exception)
            {
            }
        }

        #endregion

        #region 写日志

        private static void WriteTxt(string fileName, string txt)
        {
            try
            {
                if (File.Exists(fileName))
                {
                    FileStream fs = new FileStream(fileName, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                    StreamWriter sr = new StreamWriter(fs, Encoding.UTF8);
                    sr.WriteLine(txt);
                    sr.Close();
                    fs.Close();
                }
                else
                {
                    FileStream fs = new FileStream(fileName, FileMode.Create, FileAccess.ReadWrite, FileShare.ReadWrite);
                    StreamWriter sr = new StreamWriter(fs, Encoding.UTF8);
                    sr.WriteLine(txt);
                    sr.Close();
                    fs.Close();
                }

            }
            catch (Exception)
            {
            }
        }

        #endregion

        #region 类和枚举

        private class Logs
        {
            public string Msg { get; set; } = string.Empty;

            public string FileName { get; set; } = string.Empty;

            /// <summary>结构化日志的分类（中文，同时作为文件目录名语义）</summary>
            public string Category { get; set; } = string.Empty;

            /// <summary>结构化日志的级别</summary>
            public LogSinkLevel Level { get; set; } = LogSinkLevel.Information;

            /// <summary>原始异常（错误日志才有，交给结构化日志保留堆栈）</summary>
            public Exception? Exception { get; set; }
        }

        private enum LogType
        {
            /// <summary>
            /// 性能
            /// </summary>
            [Description("性能日志")]
            RecordPerformance,
            /// <summary>
            /// 错误日志
            /// </summary>
            [Description("错误日志")]
            ErrorLog,
            /// <summary>
            /// 超时日志
            /// </summary>
            [Description("超时日志")]
            TimeOutLog,
            /// <summary>
            /// 调试日志
            /// </summary>
            [Description("调试日志")]
            DEBUGLog,
            /// <summary>
            /// 程序日志
            /// </summary>
            [Description("程序日志")]
            SysData,
            /// <summary>
            /// JS日志
            /// </summary>
            [Description("JS日志")]
            JSLog,
            /// <summary>
            /// TestNet日志
            /// </summary>
            [Description("TestNet日志")]
            TestNetLog,
            /// <summary>
            /// 离线保存日志
            /// </summary>
            [Description("离线保存日志")]
            OfflineLog,
        }

        #endregion

        #region 计时操作

        /// <summary>
        /// 计时操作
        /// </summary>
        /// <param name="sw"></param>
        /// <param name="name"></param>
        public static void StartTiming(Stopwatch sw, string name = "T1")
        {
            if (sw != null)
            {
                sw.Reset();
                sw.Start();
            }
        }

        /// <summary>
        /// 计时操作
        /// </summary>
        /// <param name="sw"></param>
        /// <param name="name"></param>
        /// <returns></returns>
        public static async Task StopTiming(Stopwatch sw, string name = "T1")
        {
            if (sw != null)
            {
                sw.Stop();
                Console.WriteLine($"{name}耗时：{sw.ElapsedMilliseconds}毫秒");

                await LogSaveRecordPerformanceAsync($"{name}耗时", sw.ElapsedMilliseconds);

            }
        }

        #endregion

        #region 删除临时文件夹

        /// <summary>
        /// 干掉日志文件
        /// </summary>
        public static void DeleteLogFiles()
        {
            try
            {
                string filePath = Path.Combine(System.AppDomain.CurrentDomain.BaseDirectory, @"Data");
                string file1 = Path.Combine(filePath, LogType.RecordPerformance.ToString());
                //string file2 = Path.Combine(filePath, "ErrorLog");
                string file3 = Path.Combine(filePath, "DEBUGLog");
                string file4 = Path.Combine(filePath, "JSLog");
                string file5 = Path.Combine(filePath, "DefultLog");
                string file6 = Path.Combine(filePath, "SysData");
                string file7 = Path.Combine(filePath, "TimeOutLog");
                string file8 = Path.Combine(filePath, "TestNetLog");
                DeletePath(file1);
                //DeletePath(file2);
                DeletePath(file3);
                DeletePath(file4);
                DeletePath(file5);
                DeletePath(file6);
                DeletePath(file7);
                DeletePath(file8);
            }
            catch (Exception)
            {
            }
        }

        /// <summary>
        /// 干掉日志文件
        /// </summary>
        /// <param name="path"></param>
        private static void DeletePath(string path)
        {
            try
            {
                Directory.Delete(path, true);
            }
            catch (Exception)
            {
            }
        }

        #endregion

    }
}
