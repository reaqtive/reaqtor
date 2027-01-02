// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

namespace System.Threading;

internal sealed class AsyncLock : IDisposable
{
    private readonly SemaphoreSlim _lock;

    public AsyncLock() => _lock = new SemaphoreSlim(1);

    /// <summary>
    /// Waits until the lock is available, and takes it.
    /// </summary>
    /// <param name="token">Token to stop waiting. A canceled waiter leaves the queue and never takes the lock.</param>
    /// <returns>Task with the object to dispose in order to release the lock.</returns>
    public async Task<Releaser> EnterAsync(CancellationToken token = default)
    {
        await _lock.WaitAsync(token).ConfigureAwait(false);
        return new Releaser(this);
    }

    private void Exit() => _lock.Release();

    public void Dispose() => _lock.Dispose();

    public
#if !DEBUG
        readonly
#endif
        struct Releaser : IDisposable
    {
        private readonly AsyncLock _lock;
#if DEBUG
        private static readonly object True = true;
        private object _isDisposed;
#endif

        public Releaser(AsyncLock @lock)
        {
            _lock = @lock;
#if DEBUG
            _isDisposed = false;
#endif
        }

        public void Dispose()
        {
#if DEBUG
            if ((bool)Interlocked.Exchange(ref _isDisposed, True))
                throw new ObjectDisposedException(nameof(AsyncLock));
#endif
            _lock.Exit();
        }
    }
}
