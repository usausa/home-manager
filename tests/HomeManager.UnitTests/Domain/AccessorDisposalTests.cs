namespace HomeManager.Domain;

using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;

using HomeManager.Accessors;

using NSubstitute;

using Smart.Data;

public sealed class AccessorDisposalTests
{
    [Fact]
    public async Task AccessorDisposesOwnedConnectionWhenOpenFails()
    {
        using var connection = new OpenFailureConnection();
        var constructor = typeof(AccountAccessor).GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic, null, [typeof(IDbProvider)], null);
        Assert.NotNull(constructor);
        var accessor = Assert.IsType<AccountAccessor>(constructor.Invoke([new DelegateDbProvider(() => connection)]));
        await Assert.ThrowsAsync<InvalidOperationException>(() => accessor.QueryByNameAsync(
            "test", TestContext.Current.CancellationToken).AsTask()).ConfigureAwait(true);
        Assert.True(connection.WasDisposed);
    }

    private sealed class OpenFailureConnection : DbConnection
    {
        public bool WasDisposed { get; private set; }

        [AllowNull]
        public override string ConnectionString { get; set; } = string.Empty;

        public override string Database => string.Empty;

        public override string DataSource => string.Empty;

        public override string ServerVersion => string.Empty;

        public override ConnectionState State => ConnectionState.Closed;

        public override void Open() => throw new InvalidOperationException("open failed");

        public override Task OpenAsync(CancellationToken cancellationToken) => Task.FromException(new InvalidOperationException("open failed"));

        public override void Close()
        {
        }

        public override void ChangeDatabase(string databaseName) => throw new NotSupportedException();

        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => throw new NotSupportedException();

        protected override DbCommand CreateDbCommand() => Substitute.For<DbCommand>();

        protected override void Dispose(bool disposing)
        {
            WasDisposed = true;
            base.Dispose(disposing);
        }
    }
}
