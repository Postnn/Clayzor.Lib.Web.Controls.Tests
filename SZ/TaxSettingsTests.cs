using Kesco.App.Web.Docs.SZ;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Clayzor.Lib.Web.Controls.Tests.SZ;

/// <summary>Только вымышленные реквизиты. Один источник для редактора, печати и перехода к поручению.</summary>
public class TaxSettingsTests
{
    private static TaxSettings Read(string path)=>new(new ConfigurationBuilder().AddInMemoryCollection(
        new Dictionary<string,string?>
        {
            ["SZ:TaxConfigFile"]=path,["STP:RecipientRSId"]="77",["SZ:KBK1"]=Code(555)
        }).Build());

    private static string Code(int i)=>$"999 0 00 00000 00 0000 {i:000}";

    /// <summary>Явный профиль нельзя смешивать с отдельными настройками другого контура.</summary>
    [Fact]
    public void WholeFile()
    {
        var path=Path.GetTempFileName();
        try
        {
            var codes=string.Concat(Enumerable.Range(1,12).Select(i=>$"<add key='KBK{i}' value='{Code(i)}'/>"));
            var xml=$"""
                <configuration>
                <appSettings><add key='Date11' value='2011'/><add key='Date12' value='2012'/>
                  <add key='Date14' value='2014'/><add key='Date17' value='2017'/><add key='KBK1' value='stray'/></appSettings>
                <STP><add key='Year' value='2020'/><add key='RecipientId' value='11'/>
                  <add key='RecipientBankId' value='33'/><add key='RecipientRSId' value='22'/>
                  <add key='KBK' value='{Code(333)}'/><add key='Purpose' value='Тест'/>{codes}</STP>
                </configuration>
                """;
            File.WriteAllText(path,xml);
            var taxes=Read(path);
            Assert.Null(taxes.Warning);
            Assert.Equal(11,taxes.Single!.RecipientId);
            Assert.Equal(22,taxes.Single.RecipientRSId);
            Assert.Equal(33,taxes.Single.RecipientBankId);
            Assert.Equal(Code(333),taxes.Single.Kbk);
            Assert.Equal("21764",taxes.Periods.Visible(2017));
            Assert.Equal("26",taxes.Periods.Visible(2016));
            for(var i=1;i<=12;i++)Assert.Equal(Code(i),taxes.Code(i-1));
            Assert.Null(taxes.Code(-1));
            Assert.Null(taxes.Code(12));
            File.WriteAllText(path,xml.Replace(Code(1),"000 0 00 00000 00 0000 000").Replace(Code(4),"*")
                .Replace(Code(7),"").Replace("key='RecipientRSId'","key='Ignored'"));
            var changed=Read(path);
            Assert.Null(changed.Single);
            foreach(var part in new[]{0,3,6})Assert.Null(changed.Code(part));
            Assert.Equal(Code(2),changed.Code(1));
            File.WriteAllText(path,xml.Replace(" value='33'",""));
            Assert.Null(Read(path).Single);
            File.WriteAllText(path,xml.Replace("<add key='RecipientBankId' value='33'/>",""));
            Assert.NotNull(Read(path).Single);
            File.WriteAllText(path,xml.Replace("</STP>","<add key='Year' value='2024'/></STP>"));
            Assert.NotNull(Read(path).Warning);
            File.WriteAllText(path,"<!DOCTYPE configuration><configuration/>");
            Assert.NotNull(Read(path).Warning);
        }
        finally { File.Delete(path); }
        var missing=Read(path);
        Assert.NotNull(missing.Warning);
        Assert.False(missing.Periods.Valid);
        Assert.Null(missing.Single);
        Assert.Null(missing.Code(0));
    }
}
