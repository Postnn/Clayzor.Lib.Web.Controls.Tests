using System.Text;
using System.Xml;
using Clayzor.Lib.Entities.Documents;
using Clayzor.Lib.Entities.Documents.Payments;
using Clayzor.Lib.Entities.Documents.Payments.Bank;
using Clayzor.Lib.Web.Controls.Tests.Documents.Example;

namespace Clayzor.Lib.Web.Controls.Tests.Payments;

/// <summary>Синтетический обмен. Ни подключения к банку, ни тестовых записей в архиве.</summary>
public class BankTests
{
    private static readonly DateOnly Day=new(2024,2,29);
    private static readonly Encoding Encoding1251=CodePagesEncodingProvider.Instance.GetEncoding(1251)!;
    private static readonly BankParty A=new("Альфа","0000000001","00000810000000000001","000000001","Банк 1","00000000000000000003","000000001");
    private static readonly BankParty B=new("Бета","0000000002","00000810000000000002","000000002","Банк 2","00000000000000000004","000000002");
    private static readonly BankOrder Order=new(1,"0007",Day,10.05m,A,B,"Оплата\u00a0А\r\nБ");
    private static string Document=>"СекцияДокумент=Платежное поручение\nНомер=0007\nДатаСписано=29.02.2024\nСумма=-1,235\n"+
        $"ПлательщикСчет={A.Account}\nПлательщик1=Альфа\nПолучательСчет={B.Account}\nПолучатель=Бета {B.Inn}\n"+
        "НазначениеПлатежа=Цена = А = Б\nКонецДокумента\n";
    private static string File=>"1CClientBankExchange\nВерсияФормата=1.02\nКодировка=Windows\nРасчСчет="+A.Account+"\n"+Document+"КонецФайла\n";
    private static Statement Parse(string file)=>BankCodec.Parse(Encoding1251.GetBytes(file),A.Inn,3);

    /// <summary>Физические строки в порядке шаблона, включая пустые значения и один конец файла.</summary>
    [Fact]
    public void Bytes()
    {
        const string reference="""
            1CClientBankExchange
            ВерсияФормата=1.02
            Кодировка=Windows
            Отправитель=Программа
            ДатаНачала=29.02.2024
            ДатаКонца=29.02.2024
            РасчСчет=
            СекцияДокумент=Платежное поручение
            Номер=0007
            Дата=29.02.2024
            Сумма=10.05
            ПлательщикСчет=00000810000000000001
            Плательщик=0000000001 Альфа
            ПлательщикИНН=0000000001
            Плательщик1=Альфа
            ПлательщикРасчСчет=00000810000000000001
            ПлательщикБанк1=Банк 1
            ПлательщикБанк2=
            ПлательщикБИК=000000001
            ПлательщикКорсчет=00000000000000000003
            ПолучательСчет=00000810000000000002
            Получатель=Бета
            ПолучательИНН=0000000002
            Получатель1=Бета
            ПолучательРасчСчет=00000810000000000002
            ПолучательБанк1=Банк 2
            ПолучательБанк2=
            ПолучательБИК=000000002
            ПолучательКорсчет=00000000000000000004
            ВидПлатежа=
            ВидОплаты=01
            Код=0
            НазначениеПлатежа=Оплата А Б
            СтатусСоставителя=
            ПлательщикКПП=000000001
            ПолучательКПП=000000002
            ПоказательКБК=
            ОКАТО=
            ПоказательОснования=
            ПоказательПериода=
            ПоказательНомера=
            ПоказательДаты=
            ПоказательТипа=
            Очередность=5
            КонецДокумента
            КонецФайла
            """;
        Assert.Equal(Encoding1251.GetBytes(reference.ReplaceLineEndings("\r\n")+"\r\n"),BankCodec.Export(Day,Day,[Order]));
    }

    /// <summary>Браузер получает все символы назначения. Налоговые нули не зависят от наличия основания.</summary>
    [Theory]
    [InlineData(209)]
    [InlineData(210)]
    [InlineData(211)]
    public void Length(int length)
    {
        var text=new string('Я',length);
        var order=Order with {Purpose=text,Kbk="111 222",Territory="00000001",Status=2};
        var bytes=BankCodec.Export(Day,Day,[order,order with {Id=2,Status=null}]);
        var lines=Encoding1251.GetString(bytes).Split("\r\n");
        Assert.Equal(85,lines.Length);
        Assert.Equal(2,lines.Count(x=>x=="НазначениеПлатежа="+text));
        Assert.Equal(2,lines.Count(x=>x=="ПоказательОснования=0"));
        Assert.Equal(2,lines.Count(x=>x=="ПоказательКБК=111222"));
        Assert.Contains("СтатусСоставителя=02",lines);
        Assert.Single(lines,x=>x=="КонецФайла");
    }

    /// <summary>Запрет потерь и неявной подмены состава.</summary>
    [Fact]
    public void NoLoss()
    {
        Assert.Throws<DocumentRuleException>(()=>BankCodec.Export(Day,Day,[Order,Order]));
        Assert.Throws<DocumentRuleException>(()=>BankCodec.Export(Day,Day,[Order with {Purpose="一"}]));
        Assert.Throws<DocumentRuleException>(()=>BankCodec.Export(Day,Day,[Order with {Amount=1.235m}]));
        Assert.Throws<DocumentRuleException>(()=>BankCodec.Export(Day.AddDays(1),Day.AddDays(2),[Order]));
    }

    /// <summary>Неоднозначный файл отвергается до выдачи строк.</summary>
    [Theory]
    [InlineData("1CClientBankExchange","1C")]
    [InlineData("Windows","DOS")]
    [InlineData("1.02","9.99")]
    [InlineData("КонецФайла","")]
    [InlineData("КонецФайла","КонецФайла\nСумма=1")]
    [InlineData("КонецДокумента","")]
    [InlineData("Платежное поручение","")]
    [InlineData("Номер=0007","Номер=0007\nНомер=9999")]
    [InlineData("СекцияДокумент=","РасчСчет=2\nСекцияДокумент=")]
    public void Invalid(string before,string after)=>Assert.Throws<DocumentRuleException>(()=>Parse(File.Replace(before,after)));

    /// <summary>Запасное имя, резервные даты, точность, XML и изоляция строк с ошибкой.</summary>
    [Theory]
    [InlineData("29.02.2024")]
    [InlineData("29/02/2024")]
    [InlineData("20240229")]
    public void ParseRows(string day)
    {
        var parsed=Parse(File.Replace(Document,Document.Replace("29.02.2024",day)+Document.Replace("-1,235","0")));
        Assert.Single(parsed.Errors);
        var row=Assert.Single(parsed.Rows);
        Assert.Equal(1.235m,row.Amount);
        Assert.Equal("0007",row.Number);
        Assert.Equal(A.Inn,row.Payer.Inn);
        Assert.Equal(B.Inn,row.Recipient.Inn);
        Assert.Equal(A.Name,row.Payer.Name);
        Assert.Equal(Day,row.Date);
        Assert.False(row.Incoming);
        Assert.Equal("Цена = А = Б",BankCodec.ReadXml(row.Xml)["NaznacheniePlatezha"]);
        Assert.Equal("20240229",BankCodec.ReadXml(row.Xml)["Date"]);
        var incoming=Parse(File.Replace("РасчСчет="+A.Account,"РасчСчет="+B.Account)
            .Replace("Бета "+B.Inn,"Бета").Replace("ДатаСписано","ДатаПоступило"));
        Assert.True(Assert.Single(incoming.Rows).Incoming);
    }

    /// <summary>Ошибки XML и файлов не обходят ограничения размера и владельца.</summary>
    [Fact]
    public void Limits()
    {
        Assert.Throws<XmlException>(()=>BankCodec.ReadXml("<!DOCTYPE x [<!ENTITY z 'test'>]><ImportDocument>&z;</ImportDocument>"));
        Assert.Throws<DocumentRuleException>(()=>BankCodec.Parse(new byte[BankCodec.Limit+1],A.Inn,1));
        Assert.Throws<DocumentRuleException>(()=>BankCodec.Parse(Encoding.UTF8.GetBytes(File),A.Inn,1));
        Assert.Empty(Parse(File.Replace("Альфа","Альфа "+B.Account)).Rows);
        Assert.Empty(Parse(File.Replace("Альфа","Альфа "+A.Account+" "+B.Account)).Rows);
        Assert.Empty(Parse(File.Replace("-1,235","1.23456")).Rows);
    }

    /// <summary>Исключение по счёту строго ограничено плательщиком ПП.</summary>
    [Fact]
    public void Match()
    {
        var row=new ExchangeRow{Id=1,Client=1,Imported=DateTime.UtcNow,Date=Day.ToDateTime(default),Amount=10,Number="02",Debit=A.Account,Credit=B.Account};
        var doc=new ArchiveRow{DocumentId=9,Kind=2066,Payer=5,Recipient=6,Date=row.Date,Number="02",Amount=10,Debit=A.Account,Credit=B.Account};
        Assert.True(BankLine.Match(5,doc,row));
        Assert.False(BankLine.Match(5,doc,row with {Incoming=true}));
        Assert.False(BankLine.Match(5,doc,row with {Number="2"}));
        Assert.False(BankLine.Match(5,doc,row with {Amount=9}));
        Assert.False(BankLine.Match(5,doc,row with {Date=row.Date.AddDays(-1)}));
        Assert.True(BankLine.Match(5,doc with {WithoutAccount=true},row with {Debit=""}));
        Assert.False(BankLine.Match(5,doc with {WithoutAccount=true},row with {Credit=""}));
        Assert.False(BankLine.Match(5,doc with {Kind=2259,WithoutAccount=true},row with {Debit=""}));
        Assert.False(BankLine.Match(5,doc,row with {DocumentId=1}));
    }

    /// <summary>Распознавание кода счёта не заменяет проверку ресурса.</summary>
    [Fact]
    public void Currency()
    {
        var row=new ExchangeRow{Debit=A.Account,Imported=DateTime.UtcNow,Payload="xml"};
        Assert.Equal([2066,2339],row.Targets(183));
        Assert.Empty(row.Targets(184));
        Assert.Empty((row with {Amount=1.235m}).Targets(183));
        Assert.Equal([2339],(row with {Debit=A.Account.Replace("810","643")}).Targets(183));
        Assert.Equal([2259,2339],(row with {Debit=A.Account.Replace("810","840")}).Targets(184));
        Assert.Empty((row with {Debit="810"}).Targets(183));
        Assert.Empty((row with {DocumentId=2}).Targets(183));
    }

    /// <summary>Два состава и собственное ограничение в одном реестре с платежами без правок редактора.</summary>
    [Fact]
    public void SecondConsumer()
    {
        var registry=PaymentDefinitions.Register().Add(WorkOrderDefinition.Create());
        var def=registry.Get<WorkOrder>(WorkOrderDefinition.Code);
        var data=new DocumentContent<WorkOrder>(new(Day,"","","",NumberChoice.Generate),new("Ремонт",100),
            new(0,[],def.Bases),WorkOrderDefinition.Initial(0));
        Assert.NotNull(def.RestrictSign!(data,SignatureKind.Final));
        var sets=data.Sections;
        sets=sets.With(sets.Get<Assignment>("assignments").Add(new(2,40)));
        Assert.NotNull(def.RestrictSign(data with {Sections=sets},SignatureKind.Final));
        sets=sets.With(sets.Get<ServiceLine>("services").Add(new(2,1,25,0)));
        Assert.Null(def.RestrictSign(data with {Sections=sets},SignatureKind.Final));
        Assert.Empty(def.Check!(data with {Sections=sets}));
        Assert.IsType<DocumentDefinition<PaymentOrder>>(registry.Get<PaymentOrder>(2066));
    }
}
