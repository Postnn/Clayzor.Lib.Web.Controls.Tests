using Bunit;
using Clayzor.Lib.Web.Controls.Components.Filter;
using Clayzor.Lib.Web.Controls.Components.Grid;
using Dapper;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Штатная таблица на форме поиска складов.</summary>
public sealed class StoreGridTests
{
    private static ScriptEntry Row(int id=31) => Script.Rows(Script.Row(("Id",id),("Name","Склад"),("Total",1)));
    private static StoreStageScreen Screen(string url,params ScriptEntry[] rows) => new(url,new(new(rows),false));

    /// <summary>Проверяет границы на экране и в команде, включая сортировку по договору.</summary>
    [Theory]
    [InlineData("20240229")]
    [InlineData("1")]
    [InlineData("0")]
    public async Task Date(string value)
    {
        await using var v=Screen("StoreActual="+value,Row(),Row(32));
        await v.Find();
        var grid=v.Page.FindComponent<ClayGrid<object>>().Instance;
        Assert.Single(grid.ActiveCompositeFilter!.Nodes);
        var date=Assert.Single(v.Persons.ParameterLog.Single().Values.OfType<DateTime>().Distinct());
        if (value.Length==8) Assert.Equal(new DateTime(2024,2,29),date);
        Assert.Empty(v.Page.FindAll(".store-expand,.store-sort,.store-setup,.clay-vf-icon"));
        await v.Click("[data-col-sql='AgreementId']");
        v.Page.WaitForAssertion(()=>Assert.Single(v.Page.FindAll("[data-store-id='32']")));
        Assert.Contains("ORDER BY AgreementId ASC, Id",v.Persons.CommandLog.Last());
        Assert.All(v.Persons.CommandLog,sql=>
        {
            Assert.DoesNotContain("vwКарточки",sql);
            Assert.Contains(value=="0" ? "ValidFrom > @p0 OR ValidThrough < @p1" :
                "(ValidFrom <= @p0 OR ValidFrom IS NULL) AND (ValidThrough >= @p2 OR ValidThrough IS NULL)",sql);
        });
    }

    /// <summary>Права проверяются повторно и запрет не расширяет выдачу.</summary>
    [Fact]
    public async Task Conditions()
    {
        await using var v=Screen("StoreExcept=91",Row(),Row(32));
        await v.Find();
        var grid=v.Page.FindComponent<ClayGrid<object>>().Instance;
        Assert.Equal("Склады",grid.ConditionType);
        Assert.Equal(2,grid.Conditions.Count);
        var root=new ClayFilterGroupNode { Nodes=[
            new ColumnFilter { Column="AgreementId", Operator=ColumnFilterOperator.Equals, Value=3 },
            new ClayFilterGroupNode { Logic=LogicalOperator.Or, Nodes=[..grid.Conditions] }] };
        var saved=ClayFilterUrlHelper.Deserialize(ClayFilterUrlHelper.Serialize(root))!;
        Assert.Throws<FormatException>(()=>ClayCompositeSqlBuilder.Build(saved,new DynamicParameters(),new HashSet<string>()));
        await v.Page.InvokeAsync(()=>grid.RestoreFilter(saved));
        v.Page.WaitForAssertion(()=>Assert.Single(v.Page.FindAll("[data-store-id='32']")));
        Assert.Contains("AgreementId = @p0 AND ((Iban IS NOT NULL AND Iban<>'') OR (StorageId IS NOT NULL))",v.Persons.CommandLog.Last());
        v.Allowed=false;
        await v.Find();
        Assert.Equal(2,v.Persons.CommandLog.Count);
        Assert.Contains("недоступно",v.Page.Markup);
        Assert.Empty(v.Page.FindAll("[data-store-id]"));
    }

    /// <summary>Группировка по полному набору с раскрытием и отдельным чтением строк.</summary>
    [Fact]
    public async Task Group()
    {
        var group=Script.Rows(Script.Row(("K0","Север"),("Cnt",1)));
        await using var v=Screen("",Row(),group,group,Row(45));
        await v.Find();
        var grid=v.Page.FindComponent<ClayGrid<object>>().Instance;
        await v.Page.InvokeAsync(()=>((IClayGrid)grid).AddGroupAsync("Branch"));
        Assert.Contains("GROUP BY Branch",v.Persons.CommandLog.Last());
        Assert.Contains("Север",v.Page.Markup);
        var header=Assert.IsType<GroupHeaderRow>(Assert.Single(grid.Items));
        await v.Page.InvokeAsync(()=>grid.OnGroupToggle.InvokeAsync(header));
        Assert.Contains("Branch = @key0",v.Persons.CommandLog.Last());
        Assert.Single(v.Page.FindAll("[data-store-id='45']"));
    }

    /// <summary>Команда в дочерней группе, подстановка подписи и удаление. Обычная группа без меню.</summary>
    [Fact]
    public async Task Editor()
    {
        await using var v=Screen("",Row());
        await v.Find();
        var grid=v.Page.FindComponent<ClayGrid<object>>().Instance;
        var child=new ClayFilterGroupNode { Logic=LogicalOperator.Or };
        var root=new ClayFilterGroupNode { Nodes=[child] };
        var plain=v.Render<ClayFilterGroup>(p=>p.Add(x=>x.Node,root).Add(x=>x.Columns,[]));
        Assert.DoesNotContain("Доп. условие",plain.Markup);
        var editor=v.Render<ClayFilterGroup>(p=>p.Add(x=>x.Node,root).Add(x=>x.Columns,[])
            .Add(x=>x.Conditions,grid.Conditions).Add(x=>x.IsRoot,true));
        editor.FindAll(".clay-filter-group--indented button").Single(x=>x.TextContent.Contains("Доп. условие")).Click();
        var menu=v.Popovers;
        await menu.FindAll(".mud-menu-item").Single(x=>x.TextContent.Contains("С IBAN")).ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs());
        Assert.Equal(801,Assert.IsType<ClayNamedCondition>(Assert.Single(child.Nodes)).Id);
        Assert.Contains("С IBAN",editor.Find(".clay-filter-leaf").TextContent);
        editor.Find(".clay-filter-leaf button").Click();
        Assert.Empty(child.Nodes);
    }

    /// <summary>Штатные команды и единственная строка поиска доступны до первого запроса.</summary>
    [Fact]
    public async Task Toolbar()
    {
        await using var v=Screen("",Row());
        Assert.Single(v.Page.FindAll(".clay-grid-search input"));
        Assert.Empty(v.Page.FindAll(".clay-search-input input,.clay-vf-icon,.store-clear,.clay-search-controls,.clay-search-entry"));
        Assert.Equal(14,v.Page.FindAll("thead .clay-column-menu:not(.column-menu-mobile)").Count);
        foreach(var selector in new[]{".filter-tray",".toolbar-columns-btn",".toolbar-select-btn",".toolbar-batch-btn",".grouping-toggle-btn"})
            Assert.NotEmpty(v.Page.FindAll(selector));
        await v.Find();
        Assert.Single(v.Page.FindAll("thead .clay-grid-service-add"));
        Assert.Single(v.Page.FindAll("tbody .clay-grid-service-cell .store-edit"));
        Assert.Empty(v.Page.FindAll(".store-grid-name .store-edit"));
        await v.Click(".toolbar-select-btn");
        Assert.NotEmpty(v.Page.FindAll("tbody [role=checkbox]"));
        Assert.Equal(ColumnMenuMode.Always,v.Page.FindComponent<ClayGrid<object>>().Instance.Options.ColumnMenuMode);
    }
}
