using System.Threading;

namespace VMManager.ViewModels
{
    /// <summary>Bir makine üzerinde süren işlem.</summary>
    public class VmOperation
    {
        public VmOperation(string text)
        {
            Text = text;
        }

        public string Text { get; set; }

        /// <summary>Misafirin kapanması bekleniyor; beklemekten vazgeçilebilir.</summary>
        public bool IsWaitingForShutdown { get; set; }

        public CancellationTokenSource Cancellation { get; } = new();
    }
}
