using System;
using System.Runtime.InteropServices;

namespace Pomona.Services
{
    /// <summary>Windows'tan istenen iki şey: kapanışı bekletmek ve uyumamak.</summary>
    public interface ISystemGuard
    {
        void BlockShutdown(string reason);
        void AllowShutdown();
        void KeepAwake(bool on);
    }

    /// <summary>Pencere ve uyku istekleri, pencereyi oluşturan iş parçacığından yapılmalıdır.</summary>
    public sealed class WindowsGuard : ISystemGuard
    {
        private const uint Continuous = 0x80000000;
        private const uint SystemRequired = 0x00000001;

        private readonly Func<nint> window;

        public WindowsGuard(Func<nint> window) => this.window = window;

        // Windows kapanış ekranında bu neden gösterilir.
        public void BlockShutdown(string reason)
        {
            nint handle = window();
            ShutdownBlockReasonDestroy(handle);
            ShutdownBlockReasonCreate(handle, reason);
        }

        public void AllowShutdown() => ShutdownBlockReasonDestroy(window());

        // Ekran kapanabilir; yalnızca boşta kalınca uyku engellenir.
        public void KeepAwake(bool on) =>
            SetThreadExecutionState(on ? Continuous | SystemRequired : Continuous);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool ShutdownBlockReasonCreate(nint window, string reason);

        [DllImport("user32.dll")]
        private static extern bool ShutdownBlockReasonDestroy(nint window);

        [DllImport("kernel32.dll")]
        private static extern uint SetThreadExecutionState(uint flags);
    }

    /// <summary>Korunacak bir şey olduğu sürece Windows'tan kapanmamasını ve uyumamasını ister.</summary>
    public sealed class RunProtection
    {
        private readonly ISystemGuard guard;

        public RunProtection(ISystemGuard guard) => this.guard = guard;

        /// <summary>Korumanın nedeni; null ise koruma yok.</summary>
        public string? Reason { get; private set; }

        /// <returns>Neden değiştiyse true.</returns>
        public bool Set(string? reason)
        {
            if (reason == Reason)
                return false;

            if (reason == null)
                guard.AllowShutdown();
            else
                guard.BlockShutdown(reason);

            if ((reason == null) != (Reason == null))
                guard.KeepAwake(reason != null);

            Reason = reason;
            return true;
        }
    }
}
