using System;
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
        private RegisteredWaitHandle? waiting;

        private SingleInstance(Mutex mutex, EventWaitHandle show)
        {
            this.mutex = mutex;
            this.show = show;
        }

        /// <summary>
        /// Başka kopya çalışıyorsa ona haber verip null döner. <paramref name="wait"/>,
        /// kapanmakta olan kopyayı (kurulumu yeniden açarken) beklemek içindir.
        /// </summary>
        public static SingleInstance? TryAcquire(string name, TimeSpan wait)
        {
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
                return new SingleInstance(mutex, show);

            show.Set();
            show.Dispose();
            mutex.Dispose();
            return null;
        }

        /// <summary>Başka bir kopya açılmak istediğinde çağrılır (arka plan iş parçacığında).</summary>
        public void OnShowRequested(Action action) =>
            waiting = ThreadPool.RegisterWaitForSingleObject(
                show, (_, _) => action(), null, Timeout.Infinite, executeOnlyOnce: false);

        public void Dispose()
        {
            waiting?.Unregister(null);
            show.Dispose();
            mutex.Dispose();
        }
    }
}
