using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Pomona.Models;

namespace Pomona.Services
{
    /// <summary>
    /// Makineler arası ağ: her makineye ikinci bir ağ kartı eklenir ve kartlar
    /// Pomona'nın yalnızca 127.0.0.1'de dinleyen sanal anahtarına bağlanır.
    /// (Windows'ta QEMU'nun çoklu yayın ağı çalışmaz.)
    /// </summary>
    public static class MachineLan
    {
        public const int Port = 23456;
        private const string Id = "pomonalan";

        public static bool Enabled(VirtualMachine vm) =>
            vm.ExtraArgs.Any(a => a.StartsWith($"stream,id={Id},", StringComparison.Ordinal));

        /// <returns>Kullanıcının diğer ek argümanları korunarak yeni liste.</returns>
        public static List<string> Arguments(IReadOnlyList<string> current, string mac, bool enabled, int port = Port)
        {
            var result = new List<string>();

            for (int i = 0; i < current.Count; i++)
            {
                // Pomona'nın eklediği "-netdev x" ve "-device y" çiftleri çıkarılır.
                if (current[i] is "-netdev" or "-device" && i + 1 < current.Count &&
                    (current[i + 1].Contains($"id={Id},") || current[i + 1].Contains($"netdev={Id},")))
                {
                    i++;
                    continue;
                }

                result.Add(current[i]);
            }

            if (enabled)
            {
                result.Add("-netdev");
                result.Add($"stream,id={Id},server=off,addr.type=inet,addr.host=127.0.0.1,addr.port={port},reconnect-ms=1000");
                result.Add("-device");
                result.Add($"virtio-net-pci,netdev={Id},mac={Mac(mac)}");
            }

            return result;
        }

        /// <summary>Asıl kartın adresinden türetilen, ondan farklı ikinci adres.</summary>
        public static string Mac(string primary)
        {
            string[] parts = primary.Split(':');

            if (parts.Length != 6)
                parts = Guid.NewGuid().ToByteArray().Take(6).Select(b => b.ToString("x2")).ToArray();

            string prefix = primary.StartsWith("52:55:", StringComparison.OrdinalIgnoreCase) ? "52:56" : "52:55";
            return prefix + ":" + string.Join(":", parts.Skip(2));
        }

        /// <summary>reims-ctl'in beklediği, kabuk kurallarıyla tırnaklanmış tek metin.</summary>
        public static string Quote(IEnumerable<string> arguments) => string.Join(" ", arguments.Select(a =>
            a.Length > 0 && a.All(c => char.IsLetterOrDigit(c) || "-_=.,:/".Contains(c))
                ? a
                : "'" + a.Replace("'", "'\\''") + "'"));
    }

    /// <summary>
    /// Bağlanan makinelerden gelen her Ethernet çerçevesini diğerlerine iletir.
    /// QEMU "stream" biçimi: 4 bayt uzunluk (büyük uçlu) ve çerçeve.
    /// </summary>
    public sealed class LanHub : IDisposable
    {
        private const int MaxFrame = 128 * 1024;

        private readonly TcpListener listener;
        private readonly CancellationTokenSource stop = new();
        private readonly Dictionary<TcpClient, Channel<byte[]>> clients = new();

        private LanHub(TcpListener listener) => this.listener = listener;

        public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;

        public int Count
        {
            get { lock (clients) return clients.Count; }
        }

        /// <returns>Port kullanımdaysa null.</returns>
        public static LanHub? TryStart(int port)
        {
            var listener = new TcpListener(IPAddress.Loopback, port);

            try
            {
                listener.Start();
            }
            catch (SocketException)
            {
                return null;
            }

            var hub = new LanHub(listener);
            _ = hub.AcceptAsync();
            return hub;
        }

        private async Task AcceptAsync()
        {
            try
            {
                while (!stop.IsCancellationRequested)
                    _ = ServeAsync(await listener.AcceptTcpClientAsync(stop.Token));
            }
            catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException)
            {
            }
        }

        private async Task ServeAsync(TcpClient client)
        {
            // Yavaş okuyan makine diğerlerini bekletmez; en eski çerçeve atılır.
            Channel<byte[]> queue = Channel.CreateBounded<byte[]>(
                new BoundedChannelOptions(512) { FullMode = BoundedChannelFullMode.DropOldest });

            lock (clients)
                clients[client] = queue;

            try
            {
                client.NoDelay = true;
                NetworkStream stream = client.GetStream();
                _ = SendAsync(stream, queue);

                var header = new byte[4];

                while (true)
                {
                    await stream.ReadExactlyAsync(header, stop.Token);
                    int length = BinaryPrimitives.ReadInt32BigEndian(header);

                    if (length is <= 0 or > MaxFrame)
                        break;

                    var frame = new byte[4 + length];
                    header.CopyTo(frame, 0);
                    await stream.ReadExactlyAsync(frame.AsMemory(4), stop.Token);

                    lock (clients)
                    {
                        foreach ((TcpClient other, Channel<byte[]> target) in clients)
                        {
                            if (other != client)
                                target.Writer.TryWrite(frame);
                        }
                    }
                }
            }
            catch (Exception ex) when (
                ex is IOException or OperationCanceledException or SocketException
                    or ObjectDisposedException or InvalidOperationException)
            {
                // Makine kapandı.
            }
            finally
            {
                lock (clients)
                    clients.Remove(client);

                queue.Writer.TryComplete();
                client.Dispose();
            }
        }

        private async Task SendAsync(NetworkStream stream, Channel<byte[]> queue)
        {
            try
            {
                await foreach (byte[] frame in queue.Reader.ReadAllAsync(stop.Token))
                    await stream.WriteAsync(frame, stop.Token);
            }
            catch (Exception ex) when (
                ex is IOException or OperationCanceledException or SocketException or ObjectDisposedException)
            {
            }
        }

        public void Dispose()
        {
            stop.Cancel();
            listener.Stop();

            lock (clients)
            {
                foreach (TcpClient client in clients.Keys)
                    client.Dispose();

                clients.Clear();
            }
        }
    }
}
