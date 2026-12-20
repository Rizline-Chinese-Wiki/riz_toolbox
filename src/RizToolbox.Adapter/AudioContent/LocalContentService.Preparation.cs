using System.Security.Cryptography;
using RizToolbox.Core;
using RizToolbox.Sdk;

namespace RizToolbox.Adapter.AudioContent;

internal sealed partial class LocalContentService
{
    // Hold the lane until commit or cancellation, so waiting callers retain
    // only their small request graphs, never a queue of decoded covers or PCM.
    internal const int MaximumPendingBatches = 8;
    private readonly SemaphoreSlim _preparation = new(1, 1);
    private readonly CancellationTokenSource _shutdown = new();
    private int _pendingBatches;

    private sealed record PreparedAsset(object Payload, long Bytes, string? Digest = null);
    private sealed record PreparedBatch(ContentFileAccess.Roots Roots, PreparedAsset[] Assets);

    private PreparedAsset ReadAsset(ContentFileAccess files, string owner, LocalContentRequest request,
        CancellationToken token)
    {
        if (request.Kind == LocalContentKind.Audio && request.FormatVersion == 2)
        {
            // Reuse the streaming index. Score identity must never reopen the WAV on selection.
            var indexed = new IndexedWave(files, owner, request.File, token, _files);
            return new(indexed, LocalContentFormat.WaveIndexBytes, indexed.ContentDigest);
        }

        var bytes = files.Read(owner, request.File, token);
        if (request.Kind == LocalContentKind.Audio)
        {
            var audio = WavDecoder.Decode(bytes, token);
            return new(audio, audio.EstimatedBytes, Convert.ToHexString(SHA256.HashData(bytes)));
        }
        if (request.Kind == LocalContentKind.Cover)
        {
            var image = LocalContentFormat.DecodeCover(bytes);
            return new(image, LocalContentFormat.CoverBytes(image));
        }
        return new(ChartJsonValidator.Validate(bytes, token), LocalContentFormat.ChartBytes(bytes.Length),
            Convert.ToHexString(SHA256.HashData(bytes)));
    }

    private async Task<Result<ILocalContentBatchRegistration>> PrepareAsync(IPluginContext context, Gate gate,
        IReadOnlyList<LocalContentRequest> requests, CancellationToken cancellationToken)
    {
        const string capability = AudioContentCapabilityIds.LocalContentBatch;
        static Result<ILocalContentBatchRegistration> Fail(ErrorCode code, string message) =>
            Result<ILocalContentBatchRegistration>.Fail(new(code, message, capability));

        if (Guard(gate) is { } guard) return Fail(guard.Code, guard.Message);
        if (cancellationToken.IsCancellationRequested) return Fail(ErrorCode.Cancelled, "Content preparation cancelled.");
        if (Interlocked.Increment(ref _pendingBatches) > MaximumPendingBatches)
        {
            Interlocked.Decrement(ref _pendingBatches);
            return Fail(ErrorCode.QueueFull, "Local content preparation queue is full.");
        }

        try
        {
            var lifetime = context is IScopedPluginContext scoped ? scoped.Lifetime : CancellationToken.None;
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetime, _shutdown.Token);
            var token = linked.Token;
            BatchPlan plan;
            ContentFileAccess.Roots roots;
            _busy = true;
            try
            {
                token.ThrowIfCancellationRequested();
                var result = PlanBatch(context.PluginId, requests, capability);
                if (!result.Success) return Result<ILocalContentBatchRegistration>.Fail(result.Error!);
                plan = result.Value!;
                roots = _files.Capture(plan.Owner, plan.Requests);
                if (_disposed || !gate.Active) return Fail(ErrorCode.ScopeExpired, "Provider ended before preparation.");
            }
            finally { _busy = false; }

            await _preparation.WaitAsync(token).ConfigureAwait(false);
            try
            {
                return await Task.Run(async () =>
                {
                    var files = roots.Bind();
                    var assets = new PreparedAsset[plan.Requests.Length];
                    long bytes = 0;
                    for (var i = 0; i < assets.Length; i++)
                    {
                        token.ThrowIfCancellationRequested();
                        var asset = ReadAsset(files, plan.Owner, plan.Requests[i], token);
                        bytes = checked(bytes + asset.Bytes);
                        if (bytes > MaximumOwnerBytes)
                            return Fail(ErrorCode.QuotaExceeded, "Prepared content exceeds the provider byte budget.");
                        assets[i] = asset;
                    }

                    // A worker never reads the live registry or constructs Unity objects.
                    // Use the same transaction and owned cleanup as synchronous callers.
                    Result<BatchRegistration>? committed = null;
                    PreparedBatch? prepared = new(roots, assets);
                    try
                    {
                        await _main.InvokeAsync(() =>
                        {
                            committed = RegisterTransaction(context, gate, plan.Requests, token, capability, false,
                                plan, prepared);
                        }, token).ConfigureAwait(false);
                    }
                    finally { prepared = null; } // A cancelled dispatcher item can remain queued until the next frame.
                    if (committed is null) return Fail(ErrorCode.ScopeExpired, "Content publication did not run.");
                    return committed.Success
                        ? Result<ILocalContentBatchRegistration>.Ok(committed.Value!)
                        : Result<ILocalContentBatchRegistration>.Fail(committed.Error!);
                }, token).ConfigureAwait(false);
            }
            finally { _preparation.Release(); }
        }
        catch (OperationCanceledException) { return Fail(ErrorCode.Cancelled, "Content preparation cancelled."); }
        catch (DispatcherQueueFullException e) { return Fail(ErrorCode.QueueFull, e.Message); }
        catch (ObjectDisposedException e) { return Fail(ErrorCode.ScopeExpired, e.Message); }
        catch (Exception e) { return Fail(ErrorCode.ContentInvalid, e.Message); }
        finally { Interlocked.Decrement(ref _pendingBatches); }
    }
}
