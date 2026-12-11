using System;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Pomona.Services
{
    /// <summary>
    /// Çalışan makinenin QMP soketine (QEMU'nun belgeli denetim protokolü) tek komut gönderir.
    /// reims-ctl'de duraklatma komutu olmadığı için yalnızca "stop" ve durum sorgusu için kullanılır.
    /// </summary>
    public static class QmpClient
    {
        /// <returns>Yanıtın "return" alanı; soket yoksa veya yanıt alınamazsa null.</returns>
        public static async Task<string?> ExecuteAsync(string machineFolder, string command, int? pid = null)
        {
            // Klasör yolu soket için fazla uzunsa reims-ctl soketi geçici klasöre koyar.
            string? path = pid is int id && CommandLine(id) is string line && SocketPath(line) is string used
                ? used
                : Path.Combine(machineFolder, "qmp.sock");

            if (!File.Exists(path))
                return null;

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));

            try
            {
                using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                await socket.ConnectAsync(new UnixDomainSocketEndPoint(path), timeout.Token);

                await using var stream = new NetworkStream(socket);
                using var reader = new StreamReader(stream);
                await using var writer = new StreamWriter(stream) { AutoFlush = true };

                await reader.ReadLineAsync(timeout.Token);   // karşılama

                if (await SendAsync("qmp_capabilities") == null)
                    return null;

                return await SendAsync(command);

                async Task<string?> SendAsync(string name)
                {
                    await writer.WriteAsync(("{\"execute\":\"" + name + "\"}\n").AsMemory(), timeout.Token);

                    // Araya olay bildirimleri girebilir.
                    while (await reader.ReadLineAsync(timeout.Token) is string line)
                    {
                        using JsonDocument document = JsonDocument.Parse(line);

                        if (document.RootElement.TryGetProperty("return", out JsonElement result))
                            return result.GetRawText();

                        if (document.RootElement.TryGetProperty("error", out _))
                            return null;
                    }

                    return null;
                }
            }
            catch (Exception ex) when (
                ex is SocketException or IOException or OperationCanceledException or JsonException
                    or ArgumentException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        /// <summary>QEMU komut satırındaki -qmp soketinin yolu; yoksa null.</summary>
        public static string? SocketPath(string commandLine)
        {
            Match match = Regex.Match(commandLine, "-qmp\\s+\"?unix:([^,\"]+)");
            return match.Success ? match.Groups[1].Value : null;
        }

        private const int CommandLineInformation = 60;

        [DllImport("ntdll.dll")]
        private static extern int NtQueryInformationProcess(
            IntPtr process, int informationClass, IntPtr buffer, int length, out int needed);

        // Yalnızca okur; süreç yoksa veya erişilemiyorsa null.
        private static string? CommandLine(int pid)
        {
            try
            {
                using Process process = Process.GetProcessById(pid);
                const int size = 70000;
                IntPtr buffer = Marshal.AllocHGlobal(size);

                try
                {
                    if (NtQueryInformationProcess(process.Handle, CommandLineInformation, buffer, size, out _) < 0)
                        return null;

                    // UNICODE_STRING: uzunluk (bayt), en fazla uzunluk, metin işaretçisi.
                    int length = (ushort)Marshal.ReadInt16(buffer);
                    return Marshal.PtrToStringUni(Marshal.ReadIntPtr(buffer, IntPtr.Size), length / 2);
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
            catch (Exception ex) when (
                ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                return null;
            }
        }
    }
}
