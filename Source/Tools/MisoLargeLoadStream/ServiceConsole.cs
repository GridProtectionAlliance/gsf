//******************************************************************************************************
//  ServiceConsole.cs - Gbtc
//
//  Copyright © 2026, Grid Protection Alliance.  All Rights Reserved.
//
//  Licensed to the Grid Protection Alliance (GPA) under one or more contributor license agreements. See
//  the NOTICE file distributed with this work for additional information regarding copyright ownership.
//  The GPA licenses this file to you under the MIT License (MIT), the "License"; you may
//  not use this file except in compliance with the License. You may obtain a copy of the License at:
//
//      http://opensource.org/licenses/MIT
//
//  Unless agreed to in writing, the subject software distributed under the License is distributed on an
//  "AS-IS" BASIS, WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied. Refer to the
//  License for the specific language governing permissions and limitations.
//
//  Code Modification History:
//  ----------------------------------------------------------------------------------------------------
//  12/07/2026 - J. Ritchie Carroll
//       Generated original version of source code.
//
//******************************************************************************************************

using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace MisoLargeLoadStream
{
    /// <summary>
    /// Initializes an adapter in the running host service by driving its console application,
    /// e.g., openHistorianConsole.exe, with an "Initialize" command.
    /// </summary>
    /// <remarks>
    /// The tool writes output stream changes straight into the configuration database, but the running
    /// service does not notice until it reloads its configuration. The "Initialize" command reloads the
    /// configuration, which removes adapters that are no longer enabled, stopping them first, then adds
    /// newly enabled adapters - so an archived live stream releases its TCP port before the newly published
    /// live stream, normally configured with the same port, starts listening.
    /// </remarks>
    internal static class ServiceConsole
    {
        // Time allowed for console to connect to the service
        private const int ConnectTimeoutMilliseconds = 10000;

        // Time allowed for service to confirm adapter was added or initialized
        private const int ResponseTimeoutMilliseconds = 30000;

        // Time to keep echoing adapter messages after confirmation, e.g., start-up errors
        private const int SettleMilliseconds = 2000;

        // Time any single write to the console's standard input may take - a console that stops reading
        // would otherwise block the tool forever
        private const int CommandTimeoutMilliseconds = 30000;

        private const int ProcessExitTimeoutMilliseconds = 5000;

        /// <summary>
        /// Sends an "Initialize" command for an adapter through the host console application and waits for
        /// the service to confirm the adapter was added or initialized.
        /// </summary>
        /// <param name="consolePath">Full path of the host console application.</param>
        /// <param name="hostService">Host service name, used for progress messages.</param>
        /// <param name="runtimeID">Runtime ID of adapter to initialize.</param>
        /// <param name="adapterName">Adapter name, i.e., acronym, used to track service responses.</param>
        /// <param name="log">Logging function.</param>
        /// <returns><c>true</c> if service confirmed adapter initialization; otherwise <c>false</c>.</returns>
        public static bool InitializeAdapter(string consolePath, string hostService, int runtimeID, string adapterName, Action<string, ConsoleColor?> log)
        {
            if (string.IsNullOrWhiteSpace(consolePath) || !File.Exists(consolePath))
            {
                log($"WARNING: Host console application \"{consolePath}\" was not found - skipped adapter initialization.", ConsoleColor.Yellow);
                return false;
            }

            ProcessStartInfo startInfo = new()
            {
                FileName = consolePath,
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetDirectoryName(consolePath) ?? Environment.CurrentDirectory
            };

            try
            {
                using Process process = StartProcess(startInfo, log);

                if (process is null)
                {
                    log($"WARNING: Failed to start \"{consolePath}\" - skipped adapter initialization.", ConsoleColor.Yellow);
                    return false;
                }

                StreamWriter input = process.StandardInput;
                ConsoleSession session = new(adapterName, log);

                Thread stdoutThread = new(() => session.ReadOutput(process.StandardOutput)) { IsBackground = true };
                Thread stderrThread = new(() => session.ReadOutput(process.StandardError)) { IsBackground = true };

                stdoutThread.Start();
                stderrThread.Start();

                log($"Connecting to {hostService} service using {Path.GetFileName(consolePath)}...", null);

                bool confirmed = false;
                bool inputResponsive = true;

                // Service only accepts commands once it has registered the client, which it announces with a
                // "Remote client connected" message - commands sent as soon as the transport connects can be lost.
                // Should announcement never arrive, proceed anyway once transport is connected.
                if (session.Registered.Wait(ConnectTimeoutMilliseconds) || session.Connected.IsSet)
                {
                    string command = $"Initialize {runtimeID}";

                    log($"Sending command: {command}", null);
                    session.CommandSent = true;

                    inputResponsive = TryRunBounded(() =>
                    {
                        input.WriteLine(command);
                        input.Flush();
                    },
                    "send command", log);

                    if (inputResponsive)
                    {
                        if (session.Completed.Wait(ResponseTimeoutMilliseconds))
                        {
                            confirmed = !session.Failed;

                            // Keep echoing adapter messages for a moment so start-up issues, e.g., port conflicts, are visible
                            if (confirmed)
                                Thread.Sleep(SettleMilliseconds);
                        }
                        else
                        {
                            log($"WARNING: {hostService} did not confirm initialization of \"{adapterName}\" within {ResponseTimeoutMilliseconds / 1000:N0} seconds.", ConsoleColor.Yellow);
                        }
                    }
                }
                else
                {
                    log($"WARNING: Never connected to {hostService} service - is it running?", ConsoleColor.Yellow);
                }

                // Close input and terminate console, bounded since a console that has stopped reading would block
                if (inputResponsive)
                    TryRunBounded(() => input.Close(), "close standard input", log);

                try
                {
                    if (!process.HasExited)
                        process.Kill();
                }
                catch (Exception ex)
                {
                    log($"WARNING: Failed to terminate host console application: {ex.Message}", ConsoleColor.Yellow);
                }

                process.WaitForExit(ProcessExitTimeoutMilliseconds);

                stdoutThread.Join(1000);
                stderrThread.Join(1000);

                return confirmed;
            }
            catch (Exception ex)
            {
                log($"WARNING: Failed to initialize adapter \"{adapterName}\": {ex.Message}", ConsoleColor.Yellow);
                return false;
            }
        }

        // .NET Framework encodes redirected standard input with Console.InputEncoding, and the writer it creates
        // during Process.Start immediately flushes the encoding's preamble. Under a UTF-8 console code page, e.g.,
        // PowerShell 7, that puts a byte order mark ahead of the first command, which the service then rejects as
        // "Request is not supported". Swapping in a preamble free encoding for the same code page avoids this.
        private static Process StartProcess(ProcessStartInfo startInfo, Action<string, ConsoleColor?> log)
        {
            Encoding inputEncoding = null;

            try
            {
                Encoding currentEncoding = Console.InputEncoding;

                if (currentEncoding.GetPreamble().Length > 0)
                {
                    inputEncoding = currentEncoding;
                    Console.InputEncoding = currentEncoding.CodePage == Encoding.UTF8.CodePage ? new UTF8Encoding(false) : Encoding.GetEncoding(currentEncoding.CodePage);
                }
            }
            catch (Exception ex)
            {
                inputEncoding = null;
                log($"WARNING: Failed to set console input encoding, host console may not recognize command: {ex.Message}", ConsoleColor.Yellow);
            }

            try
            {
                return Process.Start(startInfo);
            }
            finally
            {
                if (inputEncoding is not null)
                {
                    try
                    {
                        Console.InputEncoding = inputEncoding;
                    }
                    catch
                    {
                        // Code page is unchanged, so failing to restore the original encoding object is harmless
                    }
                }
            }
        }

        // Runs a standard input operation with a hard time bound - writes to a pipe nobody is reading
        // block indefinitely. A timed-out operation is abandoned on its thread pool thread; it unblocks
        // when the console is killed and the pipe breaks.
        private static bool TryRunBounded(Action action, string operation, Action<string, ConsoleColor?> log)
        {
            Task task = Task.Run(action);

            try
            {
                if (task.Wait(CommandTimeoutMilliseconds))
                    return true;
            }
            catch (AggregateException ex)
            {
                log($"WARNING: Failed to {operation} to host console: {ex.InnerException?.Message ?? ex.Message}", ConsoleColor.Yellow);
                return false;
            }

            log($"WARNING: Host console stopped accepting input - gave up waiting to {operation} after {CommandTimeoutMilliseconds / 1000:N0} seconds.", ConsoleColor.Yellow);
            return false;
        }

        // State shared between console reader threads and command sequence
        private sealed class ConsoleSession
        {
            private readonly string m_adapterName;
            private readonly Action<string, ConsoleColor?> m_log;
            private readonly object m_logLock = new();

            public ConsoleSession(string adapterName, Action<string, ConsoleColor?> log)
            {
                m_adapterName = adapterName;
                m_log = log;
            }

            // Set when console transport connects to service
            public ManualResetEventSlim Connected { get; } = new(false);

            // Set when service has registered console as a remote client, i.e., ready for commands
            public ManualResetEventSlim Registered { get; } = new(false);

            public ManualResetEventSlim Completed { get; } = new(false);

            public volatile bool CommandSent;

            public volatile bool Failed;

            public void ReadOutput(StreamReader pipe)
            {
                try
                {
                    while (pipe.ReadLine() is { } line)
                        ProcessLine(line.Trim());
                }
                catch
                {
                    // Pipe closed
                }
            }

            private void ProcessLine(string line)
            {
                if (line.Length == 0)
                    return;

                if (!Registered.IsSet)
                {
                    // Only show connection progress before client registration
                    if (line.IndexOf("connect", StringComparison.OrdinalIgnoreCase) < 0 || line.IndexOf("client state", StringComparison.OrdinalIgnoreCase) >= 0)
                        return;

                    Echo(line, null);

                    if (line.StartsWith("Connected to", StringComparison.OrdinalIgnoreCase))
                        Connected.Set();
                    else if (line.StartsWith("Remote client connected", StringComparison.OrdinalIgnoreCase))
                        Registered.Set();

                    return;
                }

                // Ignore any service status backlog until command is sent
                if (!CommandSent)
                    return;

                // Service rejected command, e.g., "Failed to process request "X" - Request is not supported", or failed to reload
                if (line.IndexOf("failed to process request", StringComparison.OrdinalIgnoreCase) >= 0 || line.IndexOf("failed to load system configuration", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    Echo(line, ConsoleColor.Red);
                    Failed = true;
                    Completed.Set();
                    return;
                }

                // Only show service messages that reference the adapter
                if (line.IndexOf(m_adapterName, StringComparison.OrdinalIgnoreCase) < 0)
                    return;

                if (line.IndexOf("failed", StringComparison.OrdinalIgnoreCase) >= 0 || line.IndexOf("exception", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    Echo(line, ConsoleColor.Red);

                    if (!Completed.IsSet)
                    {
                        Failed = true;
                        Completed.Set();
                    }

                    return;
                }

                Echo(line, null);

                // Whether service added newly enabled adapter on configuration reload or reinitialized a running one,
                // the started TCP command channel, which tool always configures, confirms the stream is listening
                if (line.IndexOf("command channel started", StringComparison.OrdinalIgnoreCase) >= 0)
                    Completed.Set();
            }

            private void Echo(string line, ConsoleColor? color)
            {
                lock (m_logLock)
                    m_log($"    {line}", color);
            }
        }
    }
}
