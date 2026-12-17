using System.Diagnostics;

namespace VictoryLauncher.Infrastructure.Engine;

public sealed class EngineProcessManager
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private int _busy;

    public bool IsBusy => Volatile.Read(ref _busy) == 1;

    public async Task<int> RunAsync(
        ProcessStartInfo startInfo,
        Action<string>? onOutput = null,
        CancellationToken cancellationToken = default,
        Action? beforeStart = null)
    {
        if (!await _gate.WaitAsync(0, cancellationToken))
        {
            throw new InvalidOperationException(
                "Another engine operation is running.");
        }

        Interlocked.Exchange(ref _busy, 1);

        try
        {
            using var lease = AcquireOperation();
            beforeStart?.Invoke();
            cancellationToken.ThrowIfCancellationRequested();

            startInfo.RedirectStandardOutput = onOutput is not null;
            startInfo.RedirectStandardError = onOutput is not null;
            startInfo.CreateNoWindow = true;

            using var process = new Process
            {
                StartInfo = startInfo
            };

            var outputLock = new object();
            if (onOutput is not null)
            {
                void Capture(object sender, DataReceivedEventArgs args)
                {
                    if (args.Data is null) return;
                    lock (outputLock)
                    {
                        try { onOutput(args.Data); }
                        catch (Exception ex) { Trace.TraceError("Output handler failed: {0}", ex); }
                    }
                }
                process.OutputDataReceived += Capture;
                process.ErrorDataReceived += Capture;
            }

            if (!process.Start())
            {
                throw new InvalidOperationException(
                    "Failed to start the engine.");
            }

            if (onOutput is not null)
            {
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
            }

            try
            {
                await process.WaitForExitAsync(cancellationToken);

                return process.ExitCode;
            }
            catch (OperationCanceledException)
            {
                if (!process.HasExited)
                {
                    try
                    {
                        if (process.CloseMainWindow())
                            await Task.WhenAny(process.WaitForExitAsync(), Task.Delay(3000));
                        if (!process.HasExited)
                            process.Kill(entireProcessTree: true);
                    }
                    catch (InvalidOperationException) when (process.HasExited)
                    {
                        // Process already exited.
                    }
                    catch (Exception ex)
                    {
                        // Keep the lease if the OS refuses to stop the child.
                        await process.WaitForExitAsync();
                        throw new InvalidOperationException("Could not stop preparation. RDNA has now exited.", ex);
                    }
                }

                await process.WaitForExitAsync();

                throw;
            }
        }
        finally
        {
            Interlocked.Exchange(ref _busy, 0);
            _gate.Release();
        }
    }

    internal static IDisposable AcquireOperation()
    {
        var lease = new EventWaitHandle(false, EventResetMode.ManualReset,
            @"Local\VictoryLauncher.Rdna.Operation", out var acquired);
        try
        {
            if (!acquired) throw new InvalidOperationException("Another launcher operation is in progress.");
            EnsureEngineIsNotRunning();
            return lease;
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }

    internal static void EnsureEngineIsNotRunning()
    {
        var processes = Process.GetProcessesByName("vodka");

        try
        {
            if (processes.Length > 0)
            {
                throw new InvalidOperationException(
                    "An external Vodka instance is already running.");
            }
        }
        finally
        {
            foreach (var process in processes)
                process.Dispose();
        }
    }
}
