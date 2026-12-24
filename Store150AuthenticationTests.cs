using System.Security.Claims;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities.MedicalTests;
using Kesco.App.Web.Stores.Services;
using Microsoft.AspNetCore.Components.Authorization;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Передача имени без аутентификации не подтверждает владельца.</summary>
public sealed class Store150AuthenticationTests
{
    private sealed class State : AuthenticationStateProvider
    {
        internal bool Authenticated;
        public override Task<AuthenticationState> GetAuthenticationStateAsync() =>
            Task.FromResult(new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.Name,"fixture")],Authenticated?"test":null))));
    }

    /// <summary>При утрате подтверждения до или во время запроса кэш не заполняется.</summary>
    [Theory, InlineData(false),InlineData(true)]
    public async Task Denied(bool during)
    {
        DapperColumnMapper.Initialize();
        var auth=new State{Authenticated=during};
        var started=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var remote=new ScriptedConnection(new(),false)
        {
            Respond=cmd=>cmd.Parameters.Contains("WindowsPrincipal")
                ? new ScriptEntry{Started=started,Release=release,Rows=Store146Screen.Employee(54).Rows}
                : Script.Rows()
        };
        using var users=new DbManager("Server=synthetic",new FakeSqlErrorHandler(),()=>remote);
        var context=new StoreUserContext(auth,users);
        var load=context.RequireAsync();
        try
        {
            if(during) await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            auth.Authenticated=false;
        }
        finally { release.TrySetResult(); }
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>load);
        Assert.Null(context.CurrentUser);
        if(!during) Assert.Empty(remote.CommandLog);
        auth.Authenticated=true;
        Assert.Equal(54,(await context.RequireAsync()).Id);
        auth.Authenticated=false;
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>context.RequireAsync());
        Assert.Null(context.CurrentUser);
    }
}
