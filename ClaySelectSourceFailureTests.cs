using Clayzor.Lib.DALC;
using Clayzor.Lib.Web.Controls.Components.Select;
using Clayzor.Lib.Web.DBSelect.Employees;
using Clayzor.Lib.Web.DBSelect.Equipment;
using Clayzor.Lib.Web.DBSelect.Persons;
using Microsoft.Data.SqlClient;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверяет границу между ошибкой SQL и пустым результатом в реальных источниках ClaySelect.</summary>
public sealed class ClaySelectSourceFailureTests
{
    /// <summary>Истинный сетевой отказ должен доходить до контролов как ошибка чтения.</summary>
    [Theory]
    [InlineData("employee", false)]
    [InlineData("employee", true)]
    [InlineData("person", false)]
    [InlineData("resource", false)]
    [InlineData("resource", true)]
    public async Task RequiredLookup_PropagatesConnectionFailure(string source, bool byId)
    {
        var expected = SqlExceptionFactory.Create(53, "lookup connection unavailable");
        var connection = new ScriptedConnection(new Queue<ScriptEntry>([Script.Error(expected)]));
        using var db = new DbManager("Server=test", null, () => connection);

        Task Read<T>(IClaySelectDataSource<T, int?> lookup) where T : class => byId
            ? lookup.GetByIdAsync(42)
            : lookup.SearchAsync(new ClaySelectSearchRequest { SearchText = "test", Limit = 10 });
        Task ReadLookup() => source switch
        {
            "employee" => Read(new EmployeeSelectDataSource(db)),
            "person" => Read(new PersonSelectDataSource(db)),
            "resource" => Read(new ResourceSelectDataSource(db)),
            _ => throw new ArgumentOutOfRangeException(nameof(source)),
        };

        Assert.Same(expected, await Assert.ThrowsAsync<SqlException>(ReadLookup));
    }
}
