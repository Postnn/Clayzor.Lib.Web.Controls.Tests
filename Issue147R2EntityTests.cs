using System.Data;
using System.Data.Common;
using Clayzor.Lib.DALC;
using Clayzor.Lib.Entities;
using Clayzor.Lib.Entities.MedicalTests;
using Clayzor.Lib.Entities.Persons;
using Kesco.App.Web.Persons.Services;
using Microsoft.Extensions.Configuration;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Воспроизведение R2 issue 147: каналы, Card и rollback.</summary>
public sealed class Issue147R2EntityTests
{
    /// <summary>Инициализирует сопоставления русских колонок.</summary>
    public Issue147R2EntityTests() => DapperColumnMapper.Initialize();

    /// <summary>R2.1: заведомо неверный callback отклоняется до записи.</summary>
    [Fact]
    public void R21InvalidCallbackIsRejectedStatically()
    {
        var entry = PersonDialogEntry.Parse(new Uri(
            "http://localhost/Persons/Natural.aspx?return=1&control=p&callbackUrl=/wrong"),
            new ConfigurationBuilder().Build());
        Assert.NotNull(entry.DeliveryError);
        Assert.False(entry.CanDeliver);
    }

    /// <summary>R2.1: ключ без эффективного control отклоняется до записи.</summary>
    [Theory]
    [InlineData("http://localhost/Persons/Natural.aspx?return=1&callbackKey=k")]
    [InlineData("http://localhost/Persons/Natural.aspx?return=1&callbackUrl=DialogResult.ashx%3FcallbackKey%3Dk")]
    [InlineData("http://localhost/Persons/Natural.aspx?return=1&control=p&callbackUrl=DialogResult.ashx%3FcallbackKey%3D")]
    public void R21CallbackKeyRequiresEffectiveControl(string address)
    {
        var entry = PersonDialogEntry.Parse(new Uri(address), new ConfigurationBuilder().Build());
        Assert.NotNull(entry.DeliveryError);
        Assert.False(entry.CanDeliver);
    }

    /// <summary>R2.1: относительный callback, ключ из URL и Browse сохраняют допустимые режимы.</summary>
    [Theory]
    [InlineData("http://localhost/Persons/Natural.aspx?return=1&control=p&callbackUrl=DialogResult.ashx")]
    [InlineData("http://localhost/Persons/Natural.aspx?return=1&control=p&callbackUrl=/Persons/DialogResult.ashx&callbackKey=key")]
    [InlineData("http://localhost/Persons/Natural.aspx?return=1&control=p&callbackUrl=%2FPersons%2FDialogResult.ashx%3FcallbackKey%3DfromUrl")]
    [InlineData("http://localhost/Persons/Natural.aspx?return=1&callbackKey=k&callbackUrl=DialogResult.ashx%3Fcontrol%3Dp")]
    [InlineData("http://localhost/Persons/Natural.aspx?return=1&control=p&callbackUrl=DialogResult.ashx%3FcallbackKey%3Dk")]
    [InlineData("http://localhost/Persons/Natural.aspx")]
    public void R21AllowedChannelsRemain(string address)
    {
        var entry = PersonDialogEntry.Parse(new Uri(address), new ConfigurationBuilder().Build());
        Assert.True(entry.Return == PersonReturnMode.Browse || entry.CanDeliver, entry.DeliveryError);
    }

    /// <summary>R2.4: даты вне открытых границ не превращаются в null и не вызывают SQL.</summary>
    [Theory]
    [InlineData("1979-12-31", null)]
    [InlineData(null, "2050-01-02")]
    [InlineData("2050-01-01", null)]
    public async Task R24CardRejectsDatesOutsideOpenBoundaries(string? fromText, string? toText)
    {
        var connection = new ScriptedConnection(new(), false);
        var from = fromText is null ? (DateTime?)null : DateTime.ParseExact(fromText, "yyyy-MM-dd", null);
        var to = toText is null ? (DateTime?)null : DateTime.ParseExact(toText, "yyyy-MM-dd", null);
        using var db = new DbManager("Server=fixture", null, () => connection);
        var result = await PersonCardPeriodData.CheckAsync(db, 7, from, to);
        Assert.Null(result);
        Assert.Empty(connection.CommandLog);
    }

    /// <summary>R2.4/P22: 01.01.1980 и открытое 01.01.2050 остаются допустимыми границами.</summary>
    [Fact]
    public async Task R24Open1980And2050BoundariesRemainAllowed()
    {
        var connection = new ScriptedConnection(new([
            Script.Rows(Script.Row(("PersonId", 7), ("AccessLevel", 2), ("Verified", true))),
            Script.Rows(Script.Row(("PersonId", 7), ("Valid", 1),
                ("From", new DateTime(1980, 1, 1)), ("To", new DateTime(2050, 1, 1))))
        ]), false);
        using var db = new DbManager("Server=fixture", null, () => connection);
        var result = await PersonCardPeriodData.CheckAsync(db, 7,
            new DateTime(1980, 1, 1), new DateTime(2050, 1, 1));
        Assert.NotNull(result);
        Assert.Null(PersonCardPeriodData.ToChoice(result)!.To);
        Assert.Equal(2, connection.CommandLog.Count);
    }

    /// <summary>R2.7: составной Issues и ошибка rollback дают одну попытку и неизвестный исход.</summary>
    [Fact]
    public async Task R27CompositeIssueRollbackFailsOnceWithBothReasons()
    {
        var issue = Script.Row(("R", 1), ("КодЛица", 9), ("Кличка", "Похожее"),
            ("Поле", "ИНН"), ("Значение", "001"), ("Доступ", true));
        var users = new ScriptedConnection(new([Employee(), Script.Rows()]), false);
        var persons = new ScriptedConnection(new([new ScriptEntry { Rows = [issue], SetReaderOutputs = ReturnId(0) }]), false)
        {
            AllowTransactions = true,
            RollbackFailure = new ApplicationException("rollback failed")
        };
        var request = new PersonCompositeSaveRequest(Card()) with
        { ResponsibleEmployees = new ResponsibleMergeRequest(0, 0, [], [4]) };
        var error = await Assert.ThrowsAnyAsync<Exception>(() => PersonCompositeSaveData.SaveAsync(
            Db(persons), Db(users), "DOMAIN\\operator", request));
        var unknown = Assert.IsType<PersonSaveUnknownOutcomeException>(error);
        Assert.Equal("Card", unknown.Stage);
        Assert.Equal(1, persons.RolledBackTransactions);
        Assert.Equal(0, persons.CommittedTransactions);
        Assert.Contains("Issues", unknown.InnerException!.Message);
        Assert.Equal("rollback failed", unknown.RollbackException!.Message);
    }

    /// <summary>R2.7: одиночный путь также выполняет только один rollback при Issues.</summary>
    [Fact]
    public async Task R27SingleIssueRollbackFailsOnceWithBothReasons()
    {
        var issue = Script.Row(("R", 1), ("КодЛица", 9), ("Кличка", "Похожее"),
            ("Поле", "ИНН"), ("Значение", "001"), ("Доступ", true));
        var users = new ScriptedConnection(new([Employee(), Script.Rows()]), false);
        var persons = new ScriptedConnection(new([new ScriptEntry { Rows = [issue], SetReaderOutputs = ReturnId(0) }]), false)
        {
            AllowTransactions = true,
            RollbackFailure = new ApplicationException("rollback failed")
        };
        var error = await Assert.ThrowsAnyAsync<Exception>(() => PersonCardSaveData.SaveAsync(
            Db(persons), Db(users), "DOMAIN\\operator", Card()));
        var unknown = Assert.IsType<PersonSaveUnknownOutcomeException>(error);
        Assert.Equal("Card", unknown.Stage);
        Assert.Equal(1, persons.RolledBackTransactions);
        Assert.Contains("Issues", unknown.InnerException!.Message);
        Assert.Equal("rollback failed", unknown.RollbackException!.Message);
    }

    /// <summary>R2.7: ошибка операции или Commit и ошибка Rollback сохраняют обе причины на обоих API.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task R27OperationAndCommitRollbackFailuresKeepBothReasons(bool composite, bool commit)
    {
        var operation = new ApplicationException(commit ? "commit failed" : "operation failed");
        var persons = new ScriptedConnection(new([
            commit ? new ScriptEntry { Rows = [], SetReaderOutputs = ReturnId(42) } : Script.Error(operation)
        ]), false)
        {
            AllowTransactions = true,
            CommitFailure = commit ? operation : null,
            RollbackFailure = new ApplicationException("rollback failed")
        };
        var users = new ScriptedConnection(new([Employee(), Script.Rows()]), false);
        var task = composite
            ? PersonCompositeSaveData.SaveAsync(Db(persons), Db(users), "DOMAIN\\operator", new PersonCompositeSaveRequest(Card()))
            : PersonCardSaveData.SaveAsync(Db(persons), Db(users), "DOMAIN\\operator", Card());
        var error = await Assert.ThrowsAsync<PersonSaveUnknownOutcomeException>(() => task);
        Assert.Equal(commit ? "Commit" : "Rollback", error.Stage);
        Assert.Same(operation, error.InnerException);
        Assert.Equal("rollback failed", error.RollbackException!.Message);
        Assert.Equal(1, persons.RolledBackTransactions);
        Assert.Equal(0, persons.CommittedTransactions);
    }

    /// <summary>R2.7: отказ зависимости и ошибка отката сохраняют стадию Types и первичный Denied.</summary>
    [Fact]
    public async Task R27CompositeDeniedDependencyRollbackFailsOnceWithStage()
    {
        var persons = new ScriptedConnection(new([
            new ScriptEntry { Rows = [], SetReaderOutputs = ReturnId(42) },
            Script.Rows(), Script.Rows(Script.Row(("PersonId", 42), ("AccessLevel", 4), ("Verified", false))),
            Script.Rows()
        ]), false) { AllowTransactions = true, RollbackFailure = new ApplicationException("rollback failed") };
        var users = new ScriptedConnection(new([Employee(), Script.Rows()]), false);
        var request = new PersonCompositeSaveRequest(Card()) with { Types = new PersonTypeWriteRequest(0, 2, 0, [], [5]) };
        var error = await Assert.ThrowsAsync<PersonSaveUnknownOutcomeException>(() =>
            PersonCompositeSaveData.SaveAsync(Db(persons), Db(users), "DOMAIN\\operator", request));
        Assert.Equal("Types", error.Stage);
        Assert.Contains("Denied", error.InnerException!.Message);
        Assert.Equal("rollback failed", error.RollbackException!.Message);
        Assert.Equal(1, persons.RolledBackTransactions);
    }

    /// <summary>K11: фактический параметр даты рождения проверяется для действий 0/2, NULL и контрольного юрлица.</summary>
    [Theory]
    [InlineData("create")]
    [InlineData("create-null")]
    [InlineData("edit")]
    [InlineData("juridical")]
    public async Task K11BirthdayReadsActualSavedParameter(string mode)
    {
        DateTime? birthday = mode == "create-null" ? null : new DateTime(2000, 2, 29);
        var individual = Card();
        individual.ДатаРождения = birthday;
        var juridical = new JuridicalCardForSave
        {
            WhatDo = SaveAction.СоздатьЛицо, Кличка = "Организация",
            От = new DateTime(1980, 1, 1), До = new DateTime(2050, 1, 1)
        };
        if (mode == "edit")
        {
            individual.WhatDo = SaveAction.РедактироватьЛицо;
            individual.КодЛица = 7;
            individual.КодКарточки = 7;
            individual.От = null;
            individual.До = null;
        }
        var persons = new ScriptedConnection(new(mode == "edit"
            ? [Script.Rows(Script.Row(("PersonId", 7), ("AccessLevel", 2), ("Verified", false), ("PersonType", 2))),
                new ScriptEntry { Rows = [], SetReaderOutputs = ReturnId(7) }]
            : [new ScriptEntry { Rows = [], SetReaderOutputs = ReturnId(42) }]), false) { AllowTransactions = true };
        var users = new ScriptedConnection(new([Employee(), Script.Rows()]), false);
        var result = mode == "juridical"
            ? await PersonCardSaveData.SaveAsync(Db(persons), Db(users), "DOMAIN\\operator", juridical)
            : await PersonCardSaveData.SaveAsync(Db(persons), Db(users), "DOMAIN\\operator", individual);
        Assert.Equal(PersonSaveStatus.Saved, result.Status);
        var procedure = mode == "juridical" ? SQLQueries.SP_PersonJuridicalCardSave : SQLQueries.SP_PersonIndividualCardSave;
        var call = persons.CommandLog.IndexOf(procedure);
        var parameters = persons.ParameterLog[call];
        Assert.Equal(mode == "edit" ? (byte)2 : (byte)0, parameters["WhatDo"]);
        if (mode == "juridical") Assert.False(parameters.ContainsKey("ДатаРождения"));
        else if (birthday is null) Assert.Equal(DBNull.Value, parameters["ДатаРождения"]);
        else Assert.Equal(birthday, parameters["ДатаРождения"]);
    }

    private static IndividualCardForSave Card() => new()
    {
        WhatDo = SaveAction.СоздатьЛицо, Кличка = "Новое", ФамилияРус = "Иванова", Пол = 'М',
        От = new DateTime(1980, 1, 1), До = new DateTime(2050, 1, 1)
    };

    private static ScriptEntry Employee() => Script.Rows(Script.Row(("КодСотрудника", 4),
        ("Сотрудник", "Оператор"), ("Employee", "Operator"), ("КодЛицаЗаказчика", 1)));
    private static Action<DbParameterCollection> ReturnId(int id) => parameters =>
        parameters.Cast<DbParameter>().Single(parameter => parameter.Direction == ParameterDirection.ReturnValue).Value = id;
    private static DbManager Db(ScriptedConnection connection) => new("Server=fixture", null, () => connection);
}
