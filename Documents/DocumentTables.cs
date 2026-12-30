using System.Data;
using System.Data.Common;
using Clayzor.Lib.Entities.Documents;

namespace Clayzor.Lib.Web.Controls.Tests;

/// <summary>Формат ответов DS_doc для независимых проверок Dapper. Пакеты данных создаются заново при каждом чтении.</summary>
internal static class DocumentTables
{
    internal static DataTable Row(params (string Name,object? Value)[] columns)
    {
        DataTable result=new();
        foreach(var (name,value) in columns) result.Columns.Add(name,value?.GetType()??typeof(int));
        result.Rows.Add(columns.Select(x=>x.Value??DBNull.Value).ToArray());
        return result;
    }

    internal static ScriptEntry Sets(params DataTable[] tables) => new() { ReaderFactory=()=>new DataTableReader(tables) };

    internal static ScriptEntry Metadata(DocumentTypeInfo type,bool describe=true,bool remove=false)
    {
        var info=Row(("Code",type.Code),("Title",type.Title),("HasName",type.HasName),("NumberMode",(int)type.NumberMode),
            ("NumberAlgorithm",type.NumberAlgorithm),("AutoDate",type.AutoDate),("CanWrite",true),("CanCompare",true),
            ("CanDescribe",describe),("CanRemove",remove),("Today",new DateTime(2027,2,1)));
        var fields=new DataTable();
        foreach (var name in new[]{"Id","DocumentType","Kind","Scale"}) fields.Columns.Add(name,typeof(int));
        fields.Columns.Add("Column",typeof(string));
        foreach (var name in new[]{"Required","Multiple","Calculated"}) fields.Columns.Add(name,typeof(bool));
        fields.Columns.Add("Label",typeof(string));
        foreach (var f in type.Fields) fields.Rows.Add(f.Id,type.Code,f.Kind,f.Scale,f.Column,f.Required,f.Multiple,f.Calculated,f.Label);
        return Sets(info,fields);
    }

    internal static ScriptEntry Read(int id,int type,DocumentHeader header,DocumentValues? values,
        IEnumerable<SignFact> facts,int version=1,IEnumerable<DocumentLink>? bases=null,int[]? images=null,bool isProtected=false,
        (int Id,int Position)[]? associations=null)
    {
        var stamp=new DateTime(2027,2,1).AddMinutes(version);
        var head=Row(("Id",id),("Type",type),("ChangedBy",101),("ChangedAt",stamp),("Date",header.Date.ToDateTime(TimeOnly.MinValue)),
            ("Number",header.Number),("Name",header.Name),("Description",header.Description),("Protected",isProtected));
        var columns=DocumentValues.Names.Select(name=>(name,(values??DocumentValues.Empty)[name])).ToList();
        columns.Add(("BodyVersion",stamp));
        var data=Row(columns.ToArray());
        if (values==null) data.Clear();
        var people=Row(("Id",1),("Position",1));
        people.Clear();
        foreach(var (person,position) in associations??[])people.Rows.Add(person,position);
        var links=Row(("Id",1),("FieldId",1),("BasisId",7),("BasisType",900),("ChildId",id),
            ("BasisOrder",2),("ChildOrder",3),("ChangedAt",stamp),("ChangedBy",101));
        links.Clear();
        foreach(var link in bases??[])
            links.Rows.Add(link.Id,link.FieldId,link.BasisId,link.BasisType,link.ChildId,
                link.BasisOrder,link.ChildOrder,link.ChangedAt,link.ChangedBy);
        var raw=Row(("Id",1),("DocumentId",id),("ImageId",null),("Actor",101),("EmployeeFor",101),
            ("AtUtc",stamp),("Kind",(byte)1));
        raw.Clear();
        foreach (var f in facts)
            raw.Rows.Add(f.Id,f.DocumentId,(object?)f.ImageId??DBNull.Value,f.Actor,f.EmployeeFor,f.AtUtc,(byte)f.Kind);
        var scans=Row(("Id",1));
        scans.Clear();
        foreach(var idImage in images??[])scans.Rows.Add(idImage);
        return Sets(head,data,people,links,scans,raw);
    }

    internal static ScriptEntry History(IEnumerable<DocumentSignature> entries,short? grant)
    {
        var history=Row(("КодПодписиДокумента",1),("КодСотрудника",1),("КодСотрудникаЗА",1),("Дата",DateTime.UnixEpoch),
            ("ТипПодписи",(byte)1),("МожноУдалить",(byte)1),("ФИО",""),("ФИОЗА",""),("ТекстПодписи",""));
        history.Clear();
        foreach(var e in entries)
            history.Rows.Add(e.Fact.Id,e.Fact.Actor,e.Fact.EmployeeFor,e.Fact.AtUtc,(byte)e.Fact.Kind,(byte)(e.Removable?1:0),
                e.ActorName,e.ForName,e.Text);
        return new()
        {
            ReaderFactory=()=>history.CreateDataReader(),
            SetReaderOutputs=p=>p.Cast<DbParameter>().Single(x=>x.ParameterName=="МожноПодписать").Value=(object?)grant??DBNull.Value
        };
    }

    internal static ScriptEntry Grants(bool insert=true,bool delete=true) =>
        Sets(Row(("CanSelect",true),("CanInsert",insert),("CanDelete",delete),("CanBrowse",true)));

    internal static object? Value(this DbCommand command,string name)
    {
        var item=command.Parameters.Cast<DbParameter>().Single(x=>x.ParameterName==name).Value;
        return item is DBNull ? null : item;
    }
}
