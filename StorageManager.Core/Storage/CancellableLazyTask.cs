using System;
using System.Threading;
using System.Threading.Tasks;

namespace StorageManager.Core.Storage
{
    /// <summary>
    /// The intention of the CancellableLazyTask class is to allow a task to be cancelled in two ways.
    /// One is to cancel via the passed in cancellation token (for example, on global shutdown).
    /// Second is to cancel this particular task "manually" (e.g. when cancelling a particular background operation).
    /// 
    /// Also, instances of this class can be used in ConcurrentDictionary. 
    /// See https://andrewlock.net/making-getoradd-on-concurrentdictionary-thread-safe-using-lazy/ for the description of the problem and details of the approach.
    /// </summary>
    class CancellableLazyTask : IDisposable
    {
        private readonly Lazy<Task> _lazyTask;
        private CancellationTokenSource _cts;

        /// <summary>
        /// 
        /// </summary>
        /// <param name="gracefulShutdownToken"></param>
        /// <param name="taskFactory"></param>
        public CancellableLazyTask(CancellationToken gracefulShutdownToken, Func<CancellationToken, Func<Task>> taskFactory)
        {
            _cts = CancellationTokenSource.CreateLinkedTokenSource(gracefulShutdownToken);

            _lazyTask = new Lazy<Task>(taskFactory(_cts.Token));
        }

        /// <summary>
        /// Returns the underlying task.
        /// NOTE: If the task is not yet created it *will* be created before returning.
        /// </summary>
        public Task Task
        {
            get
            {
                return _lazyTask.Value;
            }
        }

        /// <summary>
        /// Returns true if the task has been actually created.
        /// </summary>
        public bool IsTaskCreated
        {
            get
            {
                return _lazyTask.IsValueCreated;
            }
        }

        /// <summary>
        /// Cancel the task manually
        /// </summary>
        public void Cancel()
        {
            _cts.Cancel();
        }

        #region IDisposable interface implementation

        public void Dispose()
        {
            if(_cts != null)
            {
                _cts.Dispose();
                _cts = null;
            }
        }

        #endregion IDisposable interface implementation
    }
}
