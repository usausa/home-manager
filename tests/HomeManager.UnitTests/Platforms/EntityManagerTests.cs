namespace HomeManager.Platforms;

using System.Text.Json.Nodes;

using HomeManager.Domain;
using HomeManager.Integration.Demo;
using HomeManager.Services;

public sealed class EntityManagerTests
{
    [Fact]
    public void AddEntitiesWritesInitialStateWithAttributes()
    {
        // Arrange
        var runtime = new TestRuntime();

        // Act
        var ids = runtime.Entities.AddEntities("demo", [new DemoLight("living_ceiling", "天井照明", true, true, 204)]);

        // Assert
        var state = runtime.States.GetState("light.living_ceiling");
        Assert.Equal(["light.living_ceiling"], ids);
        Assert.NotNull(state);
        Assert.Equal(StateValues.On, state.State);
        Assert.Equal("天井照明", state.Name);
        Assert.Equal(204, state.GetAttribute(AttributeNames.Brightness));
        Assert.Equal(ColorModes.Brightness, state.GetAttribute(AttributeNames.ColorMode));
        Assert.Null(state.Context.UserId);
    }

    [Fact]
    public void SuggestedObjectIdIsSlugified()
    {
        // Arrange
        var runtime = new TestRuntime();

        // Act
        var ids = runtime.Entities.AddEntities("demo", [new DemoLight("Living Ceiling", "天井照明", false, false, null)]);

        // Assert
        Assert.Equal(["light.living_ceiling"], ids);
    }

    [Fact]
    public void EntityIdGetsSuffixWhenUsedAndFallsBackToPlatform()
    {
        // Arrange
        var runtime = new TestRuntime();
        runtime.States.SetState("switch.demo", "on", null, EventContext.Create());

        // Act
        var ids = runtime.Entities.AddEntities("demo", [new NamedSwitch("テレビ"), new NamedSwitch("Living TV"), new NamedSwitch("Living TV")]);

        // Assert
        Assert.Equal(["switch.demo_2", "switch.living_tv", "switch.living_tv_2"], ids);
    }

    [Fact]
    public void DuplicateUniqueIdIsIgnored()
    {
        // Arrange
        var runtime = new TestRuntime();

        // Act
        var ids = runtime.Entities.AddEntities("demo", [new DemoSwitch("tv", "テレビ", null, true), new DemoSwitch("tv", "テレビ", null, true)]);

        // Assert
        Assert.Single(ids);
        Assert.Equal(1, runtime.Entities.Count);
    }

    [Fact]
    public void UnavailableEntityWritesUnavailableWithoutStateAttributes()
    {
        // Arrange
        var runtime = new TestRuntime();

        // Act
        runtime.Entities.AddEntities("test", [new UnavailableLight()]);

        // Assert
        var state = runtime.States.GetState("light.broken");
        Assert.Equal(StateValues.Unavailable, state?.State);
        Assert.NotNull(state?.GetAttribute(AttributeNames.SupportedColorModes));
        Assert.Null(state.GetAttribute(AttributeNames.ColorMode));
    }

    [Fact]
    public void RemovePlatformRemovesStatesAndIgnoresLaterWrites()
    {
        // Arrange
        var runtime = new TestRuntime();
        var sensor = new DemoSensor("room", "室温", DeviceClasses.Temperature, "°C", 20, null);
        runtime.Entities.AddEntities("demo", [sensor, new DemoSwitch("tv", "テレビ", null, true)]);

        // Act
        var removed = runtime.Entities.RemovePlatform("demo");
        sensor.Update(25);

        // Assert
        Assert.Equal(2, removed);
        Assert.Equal(0, runtime.States.Count);
        Assert.Empty(runtime.Entities.ListEntities());
    }

    [Fact]
    public async Task FailedEntityDoesNotPreventRemainingEntities()
    {
        var runtime = new TestRuntime();
        var ids = runtime.Entities.AddEntities("demo",
            [new DemoSwitch("first", "first", null, true), new DemoSwitch("second", "second", null, true)]);
        var call = new ServiceCall("switch", "turn_on", new JsonObject(), ServiceTarget.Of(ids), EventContext.Create());
        var visited = new List<string>();
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => runtime.Entities.CallEntitiesAsync<DemoSwitch>(
            call, (entity, _) =>
            {
                visited.Add(entity.EntityId);
                return entity.EntityId == ids[0] ? ValueTask.FromException(new InvalidOperationException("first failed")) : ValueTask.CompletedTask;
            }, TestContext.Current.CancellationToken).AsTask()).ConfigureAwait(true);
        Assert.Equal(ids, visited);
        Assert.Equal("first failed", failure.Message);
    }

    [Fact]
    public async Task MultipleFailuresKeepTheFirstException()
    {
        // Arrange
        var runtime = new TestRuntime();
        runtime.Entities.AddEntities("demo", [new DemoNumber("first", "first", 1, 0, 10, 1, null), new DemoNumber("second", "second", 1, 0, 10, 1, null)]);

        // Act & Assert
        await Assert.ThrowsAsync<ServiceValidationException>(async () => await runtime.Services.CallAsync(
            Domains.Number, PlatformServices.SetValue, new JsonObject { ["value"] = 11 }, ServiceTarget.Of("number.first", "number.second"), EventContext.Create(), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task TimeoutDoesNotPreventRemainingEntities()
    {
        // Arrange
        var runtime = new TestRuntime();
        var ids = runtime.Entities.AddEntities("demo", [new DemoSwitch("first", "first", null, true), new DemoSwitch("second", "second", null, true)]);
        var call = new ServiceCall(Domains.Switch, PlatformServices.TurnOn, new JsonObject(), ServiceTarget.Of(ids), EventContext.Create());
        var visited = new List<string>();

        // Act
        await Assert.ThrowsAsync<TaskCanceledException>(async () => await runtime.Entities.CallEntitiesAsync<DemoSwitch>(
            call,
            (entity, _) =>
            {
                visited.Add(entity.EntityId);
                return entity.EntityId == ids[0] ? ValueTask.FromException(new TaskCanceledException("timeout")) : ValueTask.CompletedTask;
            },
            TestContext.Current.CancellationToken));

        // Assert
        Assert.Equal(ids, visited);
    }

    [Fact]
    public async Task AvailableIsReadWithoutBlockingOtherCalls()
    {
        // Arrange
        var runtime = new TestRuntime();
        var entity = new ProbingSwitch(runtime.Entities);
        runtime.Entities.AddEntities("test", [entity]);
        entity.Probe = true;

        // Act
        await runtime.Services.CallAsync(Domains.Switch, PlatformServices.TurnOn, null, ServiceTarget.Of(entity.EntityId), EventContext.Create(), TestContext.Current.CancellationToken);

        // Assert
        Assert.True(entity.Completed);
    }

    [Fact]
    public async Task ConcurrentStateWritesCannotPublishAnOlderSnapshotLast()
    {
        var runtime = new TestRuntime();
        using var entity = new DelayedSwitch();
        runtime.Entities.AddEntities("test", [entity]);
        entity.BlockNextRead();
        var first = Task.Run(entity.PublishState, TestContext.Current.CancellationToken);
        await entity.ReadEntered.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken).ConfigureAwait(true);
        entity.Value = false;
        try
        {
            await Task.Run(entity.PublishState, TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken).ConfigureAwait(true);
        }
        finally
        {
            entity.ReleaseRead.Set();
            await first.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken).ConfigureAwait(true);
        }

        Assert.Equal("off", runtime.States.GetState(entity.EntityId)?.State);
    }

    private sealed class NamedSwitch : SwitchEntity
    {
        public NamedSwitch(string name)
        {
            Name = name;
        }

        public override string Name { get; }

        public override bool? IsOn => false;

        public override ValueTask TurnOnAsync(CancellationToken cancel) => ValueTask.CompletedTask;

        public override ValueTask TurnOffAsync(CancellationToken cancel) => ValueTask.CompletedTask;
    }

    private sealed class UnavailableLight : LightEntity
    {
        public override string SuggestedObjectId => "broken";

        public override bool Available => false;

        public override bool? IsOn => true;

        public override ValueTask TurnOnAsync(LightTurnOnArgs args, CancellationToken cancel) => ValueTask.CompletedTask;

        public override ValueTask TurnOffAsync(CancellationToken cancel) => ValueTask.CompletedTask;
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
                        throw new TimeoutException("State read was not released.");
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

    private sealed class ProbingSwitch : SwitchEntity
    {
        private readonly EntityManager manager;

        public ProbingSwitch(EntityManager manager)
        {
            this.manager = manager;
        }

        public bool Probe { get; set; }

        public bool Completed { get; private set; }

        public override string SuggestedObjectId => "probing";

        public override bool Available
        {
            get
            {
                if (Probe)
                {
                    Probe = false;
                    Completed = Task.Run(() => manager.ListEntities()).Wait(TimeSpan.FromSeconds(5));
                }

                return true;
            }
        }

        public override bool? IsOn => true;

        public override ValueTask TurnOnAsync(CancellationToken cancel) => ValueTask.CompletedTask;

        public override ValueTask TurnOffAsync(CancellationToken cancel) => ValueTask.CompletedTask;
    }
}
