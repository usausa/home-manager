namespace HomeManager.Platforms;

public sealed class EntityConcurrencyReviewTests
{
    [Fact]
    public async Task ConcurrentStateWritesCannotPublishAnOlderSnapshotLast()
    {
        var runtime = new TestRuntime();
        using var entity = new DelayedSwitch();
        runtime.Entities.AddEntities("review", [entity]);
        entity.BlockNextRead();
        var first = Task.Run(entity.PublishState, TestContext.Current.CancellationToken);
        await entity.ReadEntered.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken).ConfigureAwait(true);
        entity.Value = false;
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = Task.Run(() =>
        {
            started.SetResult();
            entity.PublishState();
        }, TestContext.Current.CancellationToken);
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken).ConfigureAwait(true);
            await Task.Delay(100, TestContext.Current.CancellationToken).ConfigureAwait(true);
            Assert.False(second.IsCompleted);
        }
        finally
        {
            entity.ReleaseRead.Set();
            await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken).ConfigureAwait(true);
        }

        Assert.Equal("off", runtime.States.GetState(entity.EntityId)?.State);
    }

    private sealed class DelayedSwitch : SwitchEntity, IDisposable
    {
        private int block;

        public bool Value { get; set; } = true;

        public ManualResetEventSlim ReleaseRead { get; } = new();

        public TaskCompletionSource ReadEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override string SuggestedObjectId => "concurrency";

        public override bool? IsOn
        {
            get
            {
                var value = Value;
                if (Interlocked.Exchange(ref block, 0) == 1)
                {
                    ReadEntered.SetResult();
                    if (!ReleaseRead.Wait(TimeSpan.FromSeconds(10)))
                    {
                        throw new TimeoutException("Review state read was not released.");
                    }
                }

                return value;
            }
        }

        public void BlockNextRead() => Volatile.Write(ref block, 1);

        public void PublishState() => WriteState();

        public override ValueTask TurnOnAsync(CancellationToken cancel) => ValueTask.CompletedTask;

        public override ValueTask TurnOffAsync(CancellationToken cancel) => ValueTask.CompletedTask;

        public void Dispose() => ReleaseRead.Dispose();
    }
}
