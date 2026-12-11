using System;
using System.IO;
using System.Threading;

namespace Pomona.Services
{
    /// <summary>
    /// Pomona bildirim alanında gizliyken ikinci bir kopya açılmasın: ikinci kopya
    /// ilkine "göster" der ve kapanır.
    /// </summary>
    public sealed class SingleInstance : IDisposable
    {
        private readonly Mutex mutex;
        private readonly EventWaitHandle show;
        private readonly string requestFile;
        private RegisteredWaitHandle? waiting;

        private SingleInstance(Mutex mutex, EventWaitHandle show, string requestFile)
        {
            this.mutex = mutex;
            this.show = show;
            this.requestFile = requestFile;
        }

        /// <summary>
        /// Başka kopya çalışıyorsa ona haber verip null döner. <paramref name="wait"/>,
        /// kapanmakta olan kopyayı (kurulumu yeniden açarken) beklemek içindir.
        /// </summary>
        public static SingleInstance? TryAcquire(string name, TimeSpan wait, string? request = null)
        {
            string requestFile = Path.Combine(Path.GetTempPath(), name + ".request");
            var mutex = new Mutex(false, "Local\\" + name);
            var show = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\" + name + ".Show");
            bool owned;

            try
            {
                owned = mutex.WaitOne(wait);
            }
            catch (AbandonedMutexException)
            {
                owned = true;
            }

            if (owned)
                return new SingleInstance(mutex, show, requestFile);

            if (request != null)
            {
                try
                {
                    File.WriteAllText(requestFile, request);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // İstek yazılamazsa açık pencere yine öne gelir.
                }
            }

            show.Set();
            show.Dispose();
            mutex.Dispose();
            return null;
        }

        /// <summary>Başka bir kopya açılmak istediğinde çağrılır (arka plan iş parçacığında).</summary>
        public void OnShowRequested(Action action) =>
            waiting = ThreadPool.RegisterWaitForSingleObject(
                show, (_, _) => action(), null, Timeout.Infinite, executeOnlyOnce: false);

        /// <summary>İkinci kopyanın bıraktığı istek; bir kez okunur.</summary>
        public string? TakeRequest()
        {
            try
            {
                if (!File.Exists(requestFile))
                    return null;

                string request = File.ReadAllText(requestFile);
                File.Delete(requestFile);
                return request;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        public void Dispose()
        {
            waiting?.Unregister(null);
            show.Dispose();
            mutex.Dispose();
        }
    }
}
