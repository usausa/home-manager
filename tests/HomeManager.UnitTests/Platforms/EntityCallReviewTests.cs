namespace HomeManager.Platforms;

using System.Text.Json.Nodes;

using HomeManager.Domain;
using HomeManager.Integration.Demo;
using HomeManager.Services;

public sealed class EntityCallReviewTests
{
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
}
