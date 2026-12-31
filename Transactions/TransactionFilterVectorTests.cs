using System.Globalization;
using System.Text.Json;
using Clayzor.Lib.Entities.Transactions;
using Dapper;

namespace Clayzor.Lib.Web.Controls.Tests.Transactions;

public sealed class TransactionFilterVectorTests
{
    [Fact]
    public void Q01_Q46_ActualHandlerMatchesIdsCountsAndSums()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(VectorPath));
        var rows = ReadRows(document.RootElement);
        var context = ReadContext(document.RootElement);
        var actual = new Dictionary<string, object>();
        foreach (var test in document.RootElement.GetProperty("cases").EnumerateArray())
        {
            var name = test.GetProperty("case").GetString()!;
            var input = ReadInput(test.GetProperty("input"));
            var root = TransactionLegacyFilter.Parse(input);
            var result = TransactionFilter.Apply(rows, root, context);
            var sql = TransactionFilter.BuildSql(root, new DynamicParameters());
            if (root is not null) Assert.False(string.IsNullOrWhiteSpace(sql));
            actual[name] = new { ids = result.Ids.ToArray(), count = result.Count, sums = result.Sums };
            var expected = test.GetProperty("expected");
            Assert.Equal(ReadIds(expected.GetProperty("ids")), result.Ids);
            Assert.Equal(expected.GetProperty("count").GetInt32(), result.Count);
            Assert.Equal(expected.GetProperty("sums").EnumerateObject().ToDictionary(x => x.Name,
                    x => decimal.Parse(x.Value.GetString()!, CultureInfo.InvariantCulture)),
                result.Sums.ToDictionary(x => x.Key, x => decimal.Parse(x.Value, CultureInfo.InvariantCulture)));
        }
        var output = Environment.GetEnvironmentVariable("TX_FILTER_ACTUAL");
        if (!string.IsNullOrWhiteSpace(output))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output))!);
            File.WriteAllText(output, JsonSerializer.Serialize(actual, new JsonSerializerOptions { WriteIndented = true }) + "\n");
        }
    }

    [Fact]
    public void CrossProjects_RequiresBothSidesAndPreservesCOnInversion()
    {
        Assert.Throws<FormatException>(() => TransactionLegacyFilter.Parse(new Dictionary<string, string?>
        {
            ["TransactionCPMode"] = "1", ["TransactionProjectA"] = "10"
        }));
        var root = TransactionLegacyFilter.Parse(new Dictionary<string, string?>
        {
            ["TransactionCPMode"] = "1", ["TransactionProjectA"] = "10NC", ["TransactionProjectB"] = "20N"
        });
        var special = Assert.IsType<TransactionFilterNode.Special>(Assert.IsType<TransactionFilterNode.Group>(root).Nodes.Single());
        Assert.Equal(TransactionSpecialKind.CrossProjects, special.Condition.Kind);
        Assert.True(special.Condition.Project!.Invert().IncludeChildren);
        Assert.False(special.Condition.Project.Invert().Negate);
        Assert.False(special.Condition.OtherProject!.Invert().IncludeChildren);
        Assert.False(special.Condition.OtherProject.Invert().Negate);
    }

    private static string VectorPath
    {
        get
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (directory is not null)
            {
                var candidate = Path.Combine(directory.FullName, "promts", "Transactions", "evidence", "filter-vectors.json");
                if (File.Exists(candidate)) return candidate;
                directory = directory.Parent;
            }
            throw new FileNotFoundException("filter-vectors.json");
        }
    }

    private static TransactionSearchRow[] ReadRows(JsonElement root)
    {
        var visible = root.GetProperty("visibleDocTypes").EnumerateObject()
            .ToDictionary(x => int.Parse(x.Name, CultureInfo.InvariantCulture), x => x.Value.GetInt32());
        var people = root.GetProperty("people").EnumerateArray().ToDictionary(x => x.GetProperty("id").GetInt32());
        return root.GetProperty("rows").EnumerateArray().Select(item =>
        {
            var id = item.GetProperty("id").GetInt32();
            var personB = NullableInt(item, "personB");
            var personA = NullableInt(item, "personA");
            var proof = NullableInt(item, "proof");
            return new TransactionSearchRow
            {
                Id = id,
                Date = Date(item, "date"),
                ChangedAt = Date(item, "changed"),
                Amount = Decimal(item, "amount"),
                CurrencyId = NullableInt(item, "currency"),
                TypeId = NullableInt(item, "type"),
                GroupId = NullableInt(item, "group"),
                PersonBeforeId = personB,
                PersonAfterId = personA,
                ManagerBeforeId = NullableInt(item, "managerB"),
                ManagerAfterId = NullableInt(item, "managerA"),
                ProjectBeforeId = NullableInt(item, "projectB"),
                ProjectAfterId = NullableInt(item, "projectA"),
                BasisDocumentId = NullableInt(item, "basis"),
                ProofDocumentId = proof,
                ContractDocumentId = NullableInt(item, "contract"),
                AnnexDocumentId = NullableInt(item, "annex"),
                Description = item.GetProperty("note").GetString() ?? "",
                ProofTypeId = proof.HasValue && visible.TryGetValue(proof.Value, out var type) ? type : null,
                BankBefore = Bank(personB, people),
                BankAfter = Bank(personA, people),
                ResidentBefore = Resident(personB, people),
                ResidentAfter = Resident(personA, people)
            };
        }).ToArray();
    }

    private static TransactionFilterContext ReadContext(JsonElement root)
    {
        var signed = new HashSet<(int, int, int?)>();
        foreach (var item in root.GetProperty("signedByOrFor").EnumerateArray())
        {
            var values = item.EnumerateArray().ToArray();
            signed.Add((values[0].GetInt32(), values[1].GetInt32(),
                values[2].ValueKind == JsonValueKind.Null ? (int?)null : values[2].GetInt32()));
        }
        var subtrees = root.GetProperty("subtrees").EnumerateObject().ToDictionary(x => int.Parse(x.Name, CultureInfo.InvariantCulture),
            x => (ISet<int>)x.Value.EnumerateArray().Select(y => y.GetInt32()).ToHashSet());
        var physical = root.GetProperty("people").EnumerateArray().ToDictionary(x => x.GetProperty("id").GetInt32(),
            x => (IReadOnlyCollection<int?>)x.GetProperty("physicalOpf").EnumerateArray()
                .Select(y => y.ValueKind == JsonValueKind.Null ? (int?)null : y.GetInt32()).ToArray());
        return new() { SignedByOrFor = signed, Subtrees = subtrees, PhysicalOpf = physical };
    }

    private static Dictionary<string, string?> ReadInput(JsonElement input) => input.EnumerateObject()
        .ToDictionary(x => x.Name, x => x.Value.GetString(), StringComparer.OrdinalIgnoreCase);

    private static int[] ReadIds(JsonElement value) => value.EnumerateArray().Select(x => x.GetInt32()).ToArray();

    private static int? NullableInt(JsonElement item, string name) => item.GetProperty(name).ValueKind == JsonValueKind.Null
        ? null : item.GetProperty(name).GetInt32();

    private static DateTime? Date(JsonElement item, string name) => item.GetProperty(name).ValueKind == JsonValueKind.Null
        ? null : item.GetProperty(name).GetDateTime();

    private static decimal? Decimal(JsonElement item, string name) => item.GetProperty(name).ValueKind == JsonValueKind.Null
        ? null : System.Decimal.Parse(item.GetProperty(name).GetString()!, CultureInfo.InvariantCulture);

    private static bool? Bank(int? id, Dictionary<int, JsonElement> people)
    {
        if (!id.HasValue || !people.TryGetValue(id.Value, out var person)) return null;
        return !string.IsNullOrEmpty(person.GetProperty("bik").GetString()) ||
            !string.IsNullOrEmpty(person.GetProperty("swift").GetString());
    }

    private static bool? Resident(int? id, Dictionary<int, JsonElement> people)
    {
        if (!id.HasValue || !people.TryGetValue(id.Value, out var person)) return null;
        var territory = person.GetProperty("territory").GetInt32();
        var inn = person.GetProperty("inn").GetString();
        if (territory != 188) return false;
        if (inn is null) return null;
        return !inn.StartsWith("99", StringComparison.Ordinal);
    }
}
