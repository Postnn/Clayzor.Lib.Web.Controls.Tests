using Bunit;
using Clayzor.Lib.Web.Controls.Components;
using Clayzor.Lib.Web.Controls.Components.Form;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверки общих контроллов форм Clayzor.</summary>
public sealed class ClayFormControlsTests
{
    /// <summary>TextBox передаёт значение и применяет MaxLength.</summary>
    [Fact]
    public void TextBox_BindsValueAndMaxLength()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        string? value = null;
        var cut = ctx.Render<ClayTextBox>(parameters => parameters
            .Add(component => component.ValueChanged, newValue => value = newValue)
            .Add(component => component.Options, new ClayTextBoxOptions { MaxLength = 100, Required = true }));

        cut.Find("input").Input("Model");

        Assert.Equal("Model", value);
        Assert.Equal("100", cut.Find("input").GetAttribute("maxlength"));
        Assert.Contains("mud-input-outlined", cut.Markup);
    }

    /// <summary>ClayText использует общую внешнюю подпись и сохраняет механику TextBox.</summary>
    [Fact]
    public void ClayText_LabelRemainsVisibleAndBindingIsPreserved()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        string? value = null;
        var cut = ctx.Render<ClayText>(parameters => parameters
            .Add(component => component.ValueChanged, newValue => value = newValue)
            .Add(component => component.Options, new ClayTextOptions { Label = "Название территории", MaxLength = 80 }));

        cut.Find("input").Input("Монголия");

        Assert.Equal("Монголия", value);
        Assert.Equal("Название территории:", cut.Find(".clay-field-label").TextContent.Trim());
        Assert.Equal(cut.Find("input").Id, cut.Find(".clay-field-label").GetAttribute("for"));
        Assert.Null(cut.Find("input").GetAttribute("placeholder"));
        Assert.Equal("80", cut.Find("input").GetAttribute("maxlength"));
        Assert.Contains("clay-text", cut.Markup);
        Assert.Contains("clay-field--above", cut.Markup);
        Assert.DoesNotContain("mud-input-label-outlined", cut.Markup);
    }

    /// <summary>Общий каркас поддерживает подпись слева с корректной связью label/input.</summary>
    [Fact]
    public void ClayText_SupportsLeftLabelPlacement()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        var cut = ctx.Render<ClayText>(parameters => parameters.Add(component => component.Options,
            new ClayTextOptions { Label = "Сетевое имя", Required = true, LabelPlacement = ClayLabelPlacement.Left }));

        Assert.Contains("clay-field--left", cut.Markup);
        Assert.Equal("Сетевое имя:*", cut.Find(".clay-field-label").TextContent.Trim());
        Assert.Equal(cut.Find("input").Id, cut.Find(".clay-field-label").GetAttribute("for"));
    }

    /// <summary>Нулевой MaxLength означает отсутствие прикладного ограничения и разрешает ручной ввод.</summary>
    [Fact]
    public void TextArea_ZeroMaxLength_DoesNotProduceZeroHtmlLimit()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        string? value = null;
        var cut = ctx.Render<ClayTextArea>(parameters => parameters
            .Add(component => component.ValueChanged, newValue => value = newValue)
            .Add(component => component.Options, new ClayTextAreaOptions { MaxLength = 0 }));

        cut.Find("textarea").Input("template");

        Assert.Equal("template", value);
        Assert.Equal(int.MaxValue.ToString(), cut.Find("textarea").GetAttribute("maxlength"));
    }

    /// <summary>Time использует общий компактный класс и отображает секунды полностью.</summary>
    [Fact]
    public async Task Time_UsesSharedCompactClassAndSecondsFormat()
    {
        await using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        var cut = ctx.Render<ClayTime>(parameters => parameters
            .Add(component => component.Value, TimeSpan.Zero));

        Assert.NotNull(cut.Find(".clay-time.mud-picker"));
        Assert.Equal("00:00:00", cut.Find("input").GetAttribute("value"));
    }

    /// <summary>DatePicker использует общий класс фиксированной ширины и полный формат даты.</summary>
    [Fact]
    public async Task DatePicker_UsesSharedFixedWidthClassAndFullDate()
    {
        await using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        var cut = ctx.Render<ClayDatePicker>(parameters => parameters
            .Add(component => component.Value, new DateTime(2026, 11, 22)));

        Assert.NotNull(cut.Find(".clay-date.mud-picker"));
        Assert.Equal("22.11.2026", cut.Find("input").GetAttribute("value"));
    }

    /// <summary>ClayDateTime объединяет дату и время под общей подписью и сохраняет независимые настройки ввода.</summary>
    [Fact]
    public async Task DateTime_UsesSharedLabelLayoutAndDraftKeys()
    {
        await using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        var cut = ctx.Render<ClayDateTime>(parameters => parameters
            .Add(component => component.Date, new DateTime(2026, 11, 22))
            .Add(component => component.Time, new TimeSpan(14, 15, 16))
            .Add(component => component.DateModified, true)
            .Add(component => component.Options, new ClayDateTimeOptions
            {
                Label = "Начало", LabelPlacement = ClayLabelPlacement.Left, Required = true,
                DateDraftKey = "period.date", TimeDraftKey = "period.time",
            }));

        Assert.Equal("Начало:*", cut.Find(".clay-field-label").TextContent.Trim());
        Assert.NotNull(cut.Find(".clay-date-time.clay-date-time--with-time"));
        Assert.Equal("22.11.2026", cut.Find("input").GetAttribute("value"));
        Assert.Equal("14:15:16", cut.FindAll("input")[1].GetAttribute("value"));
        Assert.NotNull(cut.Find("[data-draft-key='period.date']"));
        Assert.NotNull(cut.Find("[data-draft-key='period.time']"));
        Assert.NotNull(cut.Find("[data-clay-field-changed]"));
    }

    /// <summary>ClayDateTime может отображать только календарную дату.</summary>
    [Fact]
    public async Task DateTime_CanHideTime()
    {
        await using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        var cut = ctx.Render<ClayDateTime>(parameters => parameters
            .Add(component => component.Options, new ClayDateTimeOptions { ShowTime = false }));

        Assert.Single(cut.FindComponents<ClayDatePicker>());
        Assert.Empty(cut.FindComponents<ClayTime>());
        Assert.DoesNotContain("clay-date-time--with-time", cut.Markup);
    }

    /// <summary>Changed запрашивает смещение на дату записи, учитывая сезонные переходы.</summary>
    [Fact]
    public void Changed_UsesOffsetAtRecordedUtcDate()
    {
        using var ctx = new BunitContext();
        var summer = new DateTime(2026, 7, 15, 12, 0, 0, DateTimeKind.Utc);
        var winter = new DateTime(2026, 1, 15, 12, 0, 0, DateTimeKind.Utc);
        var summerUtc = summer.ToString("O");
        var winterUtc = winter.ToString("O");
        ctx.JSInterop.Setup<int>("clayGridTimeZone.getOffsetMinutes", invocation =>
            invocation.Arguments.Count == 1 && Equals(invocation.Arguments[0], summerUtc)).SetResult(120);
        ctx.JSInterop.Setup<int>("clayGridTimeZone.getOffsetMinutes", invocation =>
            invocation.Arguments.Count == 1 && Equals(invocation.Arguments[0], winterUtc)).SetResult(60);
        var cut = ctx.Render<ClayChanged>(parameters => parameters
            .Add(component => component.ChangedById, 3)
            .Add(component => component.ChangedByName, "Иван Иванов")
            .Add(component => component.ChangedAt, summer));

        cut.WaitForAssertion(() => Assert.Contains("15.07.2026 14:00:00", cut.Markup));
        cut.Render(parameters => parameters.Add(component => component.ChangedAt, winter));

        cut.WaitForAssertion(() => Assert.Contains("15.01.2026 13:00:00", cut.Markup));
        var invocations = ctx.JSInterop.Invocations
            .Where(invocation => invocation.Identifier == "clayGridTimeZone.getOffsetMinutes").ToArray();
        Assert.Equal(2, invocations.Length);
        Assert.Equal(summerUtc, invocations[0].Arguments.Single());
        Assert.Equal(winterUtc, invocations[1].Arguments.Single());
    }

    /// <summary>Changed сохраняет дату и технический идентификатор недоступного автора.</summary>
    [Fact]
    public void Changed_UnknownAuthorKeepsAuditVisible()
    {
        using var ctx = new BunitContext();
        var changedAt = new DateTime(2013, 3, 14, 20, 29, 21, DateTimeKind.Utc);
        ctx.JSInterop.Setup<int>("clayGridTimeZone.getOffsetMinutes", invocation =>
            Equals(invocation.Arguments.Single(), changedAt.ToString("O"))).SetResult(60);
        var cut = ctx.Render<ClayChanged>(parameters => parameters
            .Add(component => component.ChangedById, 0)
            .Add(component => component.ChangedAt, changedAt));

        cut.WaitForAssertion(() => Assert.Contains("14.03.2013 21:29:21", cut.Markup));
        Assert.Contains("#0", cut.Find(".clay-changed-user").TextContent);
    }

    /// <summary>LocalTime применяет смещение браузера на дату события, включая лето и зиму.</summary>
    [Fact]
    public void LocalTime_UsesOffsetAtRecordedUtcDate()
    {
        using var ctx = new BunitContext();
        var summer = new DateTime(2026, 7, 15, 12, 0, 0, DateTimeKind.Utc);
        var winter = new DateTime(2026, 1, 15, 12, 0, 0, DateTimeKind.Utc);
        ctx.JSInterop.Setup<int>("clayGridTimeZone.getOffsetMinutes", invocation =>
            Equals(invocation.Arguments.Single(), summer.ToString("O"))).SetResult(120);
        ctx.JSInterop.Setup<int>("clayGridTimeZone.getOffsetMinutes", invocation =>
            Equals(invocation.Arguments.Single(), winter.ToString("O"))).SetResult(60);
        var cut = ctx.Render<ClayLocalTime>(parameters => parameters.Add(component => component.Value, summer));

        cut.WaitForAssertion(() => Assert.Equal("15.07.2026 14:00:00", cut.Find("time").TextContent));
        cut.Render(parameters => parameters.Add(component => component.Value, winter));

        cut.WaitForAssertion(() => Assert.Equal("15.01.2026 13:00:00", cut.Find("time").TextContent));
    }

    /// <summary>LocalTime трактует SQL datetime с Kind=Unspecified как UTC.</summary>
    [Fact]
    public void LocalTime_UnspecifiedDatabaseValue_UsesClientOffset()
    {
        using var ctx = new BunitContext();
        var databaseValue = new DateTime(2026, 1, 15, 9, 0, 0, DateTimeKind.Unspecified);
        var utc = DateTime.SpecifyKind(databaseValue, DateTimeKind.Utc);
        ctx.JSInterop.Setup<int>("clayGridTimeZone.getOffsetMinutes", invocation =>
            Equals(invocation.Arguments.Single(), utc.ToString("O"))).SetResult(180);
        var cut = ctx.Render<ClayLocalTime>(parameters => parameters.Add(component => component.Value, databaseValue));

        cut.WaitForAssertion(() => Assert.Equal("15.01.2026 12:00:00", cut.Find("time").TextContent));
    }

    /// <summary>Все редакторы получают единую подпись, ссылку и локальное время, пустая строка не выводится.</summary>
    [Fact]
    public async Task EntityForm_CentralChangeInfo()
    {
        await using var ctx = new BunitContext();
        ctx.Services.AddMudServices();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.JSInterop.Setup<int>("clayGridTimeZone.getOffsetMinutes", _ => true).SetResult(-180);
        var stamp = new DateTime(2026, 12, 16, 10, 30, 0, DateTimeKind.Utc);
        var cut = ctx.Render<ClayEntityForm>(p => p.Add(c => c.Changed, new ClayChangeInfo(4, "Редактор", stamp, "/employee/4"))
            .Add(c => c.Footer, "<span id='presence'>Присутствие</span>"));
        var footer = cut.Find("footer.clay-entity-form-footer");
        Assert.NotNull(footer.QuerySelector("#presence"));
        Assert.Equal("Изменил:", footer.QuerySelector(".clay-changed-label")!.TextContent);
        Assert.Equal("/employee/4", footer.QuerySelector("a")!.GetAttribute("href"));
        Assert.Equal("Редактор", footer.QuerySelector("a")!.TextContent);
        cut.WaitForAssertion(() => Assert.Equal("16.12.2026 07:30:00", cut.Find("time").TextContent));
        var empty = ctx.Render<ClayEntityForm>(p => p.Add(c => c.Changed, new ClayChangeInfo(null, null, stamp)));
        Assert.Empty(empty.FindAll(".clay-entity-form-footer"));
    }

    /// <summary>Каркас оставляет toolbar и footer вне прокручиваемого содержимого.</summary>
    [Fact]
    public async Task EntityForm_KeepsToolbarAndFooterOutsideScrollableContent()
    {
        await using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        var cut = ctx.Render<ClayEntityForm>(parameters => parameters
            .Add(component => component.Toolbar, "<div id='toolbar'>Команды</div>")
            .Add(component => component.ChildContent, "<div id='body'>Поля</div>")
            .Add(component => component.Footer, "<div id='footer'>Изменения</div>"));

        Assert.NotNull(cut.Find(".clay-entity-form > .clay-entity-form-toolbar > #toolbar"));
        Assert.NotNull(cut.Find(".clay-entity-form-content > #body"));
        Assert.NotNull(cut.Find(".clay-entity-form-layout > .clay-entity-form-footer > #footer"));
        Assert.DoesNotContain("toolbar", cut.Find(".clay-entity-form-content").InnerHtml);
        Assert.DoesNotContain("footer", cut.Find(".clay-entity-form-content").InnerHtml);
    }

    /// <summary>Каркас может скрыть всю панель команд до готовности модели.</summary>
    [Fact]
    public async Task EntityForm_ToolbarVisibleFalse_HidesEntireToolbar()
    {
        await using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        var cut = ctx.Render<ClayEntityForm>(parameters => parameters
            .Add(component => component.ToolbarVisible, false)
            .Add(component => component.Toolbar, "<div id='toolbar'>Команды</div>")
            .Add(component => component.ChildContent, "<div id='body'>Поля</div>"));

        Assert.Empty(cut.FindAll(".clay-entity-form-toolbar"));
        Assert.NotNull(cut.Find(".clay-entity-form-content > #body"));

        cut.Render(parameters => parameters.Add(component => component.ToolbarVisible, true));
        Assert.NotNull(cut.Find(".clay-entity-form > .clay-entity-form-toolbar > #toolbar"));
    }

    /// <summary>Первичная загрузка скрывает всю панель, а последующие операции её не скрывают повторно.</summary>
    [Fact]
    public async Task EntityForm_InitialLoading_HidesToolbarOnlyUntilFirstReady()
    {
        await using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddMudServices();
        var cut = ctx.Render<ClayEntityForm>(parameters => parameters
            .Add(component => component.Loading, true)
            .Add(component => component.Toolbar, "<div id='toolbar'>Команды</div>")
            .Add(component => component.ChildContent, "<div id='body'>Поля</div>")
            .Add(component => component.Footer, "<div id='footer'>Изменения</div>"));
        Assert.Empty(cut.FindAll(".clay-entity-form-toolbar"));
        Assert.Empty(cut.FindAll(".clay-entity-form-content > #body"));
        Assert.Empty(cut.FindAll(".clay-entity-form-footer"));

        cut.Render(parameters => parameters.Add(component => component.Loading, false));
        Assert.NotNull(cut.Find(".clay-entity-form-toolbar"));
        Assert.NotNull(cut.Find(".clay-entity-form-content > #body"));
        Assert.NotNull(cut.Find(".clay-entity-form-footer"));

        cut.Render(parameters => parameters.Add(component => component.Loading, true));
        Assert.NotNull(cut.Find(".clay-entity-form-toolbar"));
    }

    /// <summary>Checkbox изменяется с клавиатуры и не изменяется в ReadOnly.</summary>
    [Fact]
    public void Checkbox_SupportsKeyboardAndReadOnly()
    {
        using var ctx = new BunitContext();
        bool? value = false;
        var cut = ctx.Render<ClayCheckbox>(parameters => parameters
            .Add(component => component.State, value)
            .Add(component => component.StateChanged, newValue => value = newValue));
        cut.Find("[role=checkbox]").KeyDown(new KeyboardEventArgs { Key = " " });
        Assert.True(value);

        cut.Render(parameters => parameters.Add(component => component.ReadOnly, true));
        cut.Find("[role=checkbox]").Click();
        Assert.True(value);
    }
}
