using Kesco.App.Web.Persons.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Архив P18 работает только с локальным имитатором.</summary>
public sealed class PersonArchiveP18Tests
{
    internal sealed class Client(params string[] values) : IPersonArchiveClient
    {
        private readonly Queue<string> _values = new(values);
        internal List<Guid> Calls { get; } = [];

        /// <inheritdoc />
        public Task<string> ExecuteAsync(Guid request, string command, string arguments, CancellationToken token)
        {
            Calls.Add(request);
            Assert.Equal("SEARCHDISCONNECTED", command);
            Assert.Equal("persons=7", arguments);
            return Task.FromResult(_values.Dequeue());
        }

        /// <inheritdoc />
        public Task<string> PollAsync(Guid request, CancellationToken token)
        {
            Assert.Equal(Assert.Single(Calls), request);
            return Task.FromResult(_values.Dequeue());
        }
    }

    /// <summary>У двух окон разные команды, WAIT повторяет только опрос.</summary>
    [Fact]
    public async Task TwoWindows()
    {
        var first = new Client("WAIT", "-1");
        var second = new Client("WAIT", "0");
        var a = new PersonArchiveSession(first);
        var b = new PersonArchiveSession(second);
        var pending = a.SearchAsync(7, default);
        var other = b.SearchAsync(7, default);
        Assert.Equal(PersonArchiveStatus.Wait, await a.SearchAsync(7, default));
        Assert.Equal(PersonArchiveStatus.Error, await pending);
        Assert.Equal(PersonArchiveStatus.Zero, await other);
        Assert.NotEqual(Assert.Single(first.Calls), Assert.Single(second.Calls));
    }

    /// <summary>Потеря транспорта и таймаут блокируют повтор, предварительная отмена ничего не отправляет.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Unknown(bool timeout)
    {
        var client = timeout ? new Client("WAIT") : new Client();
        var session = new PersonArchiveSession(client);
        Assert.Equal(PersonArchiveStatus.Cancelled, await session.SearchAsync(7, new CancellationToken(true)));
        Assert.Empty(client.Calls);
        Assert.Equal(PersonArchiveStatus.Unknown, await session.SearchAsync(7, default, TimeSpan.FromMilliseconds(50)));
        Assert.Equal(PersonArchiveStatus.Unknown, await session.SearchAsync(7, default));
        Assert.Single(client.Calls);
    }

    /// <summary>При закрытии окна в WAIT новых вызовов нет.</summary>
    [Fact]
    public async Task CancelAfterDispatch()
    {
        var client = new Client("WAIT", "1");
        using var cts = new CancellationTokenSource();
        var session = new PersonArchiveSession(client);
        var pending = session.SearchAsync(7, cts.Token);
        cts.Cancel();
        Assert.Equal(PersonArchiveStatus.Unknown, await pending);
        Assert.True(session.Uncertain);
        Assert.Single(client.Calls);
    }

    /// <summary>Неизвестный ответ клиента блокирует вторую команду.</summary>
    [Fact]
    public async Task Unrecognized()
    {
        var client = new Client("?");
        var session = new PersonArchiveSession(client);
        Assert.Equal(PersonArchiveStatus.Unknown, await session.SearchAsync(7, default));
        Assert.Equal(PersonArchiveStatus.Unknown, await session.SearchAsync(7, default));
        Assert.Single(client.Calls);
    }
}
