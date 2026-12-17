internal sealed class PathLease : IDisposable
{
    private readonly Semaphore semaphore;
    private PathLease(Semaphore semaphore) => this.semaphore = semaphore;
    internal static PathLease Acquire(string hash)
    {
        var semaphore = new Semaphore(1, 1, "Local\\WlaSandbox-Level-" + hash);
        if (semaphore.WaitOne(0))
            return new PathLease(semaphore);
        semaphore.Dispose();
        throw new IOException("This level already has a WLA host.");
    }
    public void Dispose()
    {
        semaphore.Release();
        semaphore.Dispose();
    }
}
