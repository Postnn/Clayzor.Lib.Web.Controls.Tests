using Kesco.App.Web.Persons.Services;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Проверяет клавиатуру, обязательность и отмену устаревших ответов выбора.</summary>
public class PersonSelectionSessionTests
{
    /// <summary>Esc восстанавливает прежнюю пару и не закрывает редактор.</summary>
    [Fact]
    public void EscapeRestoresPreviousPair()
    {
        using var session = new PersonSelectionSession();
        session.Select(new(7, "Выбрано А"));
        session.Edit("Текст Б");
        Assert.Null(session.SelectedId);
        Assert.False(session.RequiredSatisfied);
        Assert.True(session.HasUnacceptedInput);
        session.Escape();
        Assert.Equal(7, session.SelectedId);
        Assert.Equal("Выбрано А", session.Text);
        Assert.True(session.RequiredSatisfied);
        Assert.False(session.HasUnacceptedInput);
        session.Edit("");
        Assert.True(session.HasUnacceptedInput);
        session.Escape();
        Assert.Equal(7, session.SelectedId);
    }

    /// <summary>Два одинаковых названия не смешивают ID; Enter не вызывает сохранение формы.</summary>
    [Fact]
    public async Task DuplicateLabelsKeepExplicitIdWithoutFormSubmit()
    {
        using var session = new PersonSelectionSession();
        session.Edit("Одинаково");
        var result = await session.EnterAsync((_, _) =>
            Task.FromResult(new PersonSelectionSearchResult([new(1, "Одинаково"), new(2, "Одинаково")], false)));
        Assert.Equal(PersonSelectionOutcome.Choices, result.Outcome);
        Assert.Null(session.SelectedId);
        session.Select(result.Items[1]);
        Assert.Equal(2, session.SelectedId);
        Assert.Equal("Одинаково", session.Text);
    }

    /// <summary>Медленный ответ А после выбора Б не меняет ID, текст и обязательность во всех справочниках.</summary>
    [Theory]
    [InlineData("Лицо")]
    [InlineData("Территория")]
    [InlineData("Сотрудник")]
    public async Task LateResponseDoesNotReplaceNewSelection(string domain)
    {
        using var session = new PersonSelectionSession();
        session.Select(new(1, $"{domain} А"));
        session.Edit("Запрос А");
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var slow = session.EnterAsync(async (_, ct) =>
        {
            started.TrySetResult();
            await release.Task.WaitAsync(ct);
            return new PersonSelectionSearchResult([new(99, "Устаревшее А")], false);
        });
        await started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        session.Edit("Запрос Б");
        var current = await session.EnterAsync((_, _) =>
            Task.FromResult(new PersonSelectionSearchResult([new(2, $"{domain} Б")], false)));
        release.TrySetCanceled();
        var late = await slow;
        Assert.Equal(PersonSelectionOutcome.Selected, current.Outcome);
        Assert.Equal(PersonSelectionOutcome.Cancelled, late.Outcome);
        Assert.Equal(2, session.SelectedId);
        Assert.Equal($"{domain} Б", session.Text);
        Assert.True(session.RequiredSatisfied);
    }

    /// <summary>Неполная и пустая выдача не создаёт ID из текста.</summary>
    [Fact]
    public async Task HasMoreAndEmptyKeepIdUnassigned()
    {
        using var session = new PersonSelectionSession();
        session.Edit("Произвольный текст");
        var more = await session.EnterAsync((_, _) =>
            Task.FromResult(new PersonSelectionSearchResult([new(1, "Произвольный текст")], true)));
        Assert.Equal(PersonSelectionOutcome.HasMore, more.Outcome);
        Assert.Null(session.SelectedId);
        var empty = await session.EnterAsync((_, _) =>
            Task.FromResult(new PersonSelectionSearchResult([], false)));
        Assert.Equal(PersonSelectionOutcome.NoMatch, empty.Outcome);
        Assert.Null(session.SelectedId);
        Assert.False(session.RequiredSatisfied);
    }
}
