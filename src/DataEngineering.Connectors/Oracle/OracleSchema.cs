using DataEngineering.Connectors.Abstractions;
using DataEngineering.Domain;
using DataEngineering.Connectors.Sql;
using Oracle.ManagedDataAccess.Client;

namespace DataEngineering.Connectors.Oracle;

public sealed partial class OracleConnector : IDeclaredSchemaSource, ICompositeEvidenceSource
{
    public Task<CompositeLink?> MeasureAsync(ConnectorContext context,string path,CatalogForeignKey key,CancellationToken ct) =>
        key.Disabled || key.Untrusted ? Task.FromResult<CompositeLink?>(null) :
        CompositeCatalogEvidence.MeasureAsync(context,path,key.TargetPath,key.Columns,key.Name,
            ()=>new OracleConnection(BuildConnectionString(context)),Quote,CatalogMeasureDialect.Oracle,ct);

    public Task<CompositeLink?> VerifyCandidateAsync(ConnectorContext context,string source,string target,List<ForeignKeyMember> members,CancellationToken ct, bool includeEmpty = false) =>
        CompositeCatalogEvidence.MeasureAsync(context,source,target,members,null,
            ()=>new OracleConnection(BuildConnectionString(context)),Quote,CatalogMeasureDialect.Oracle,ct, includeEmpty);

    public async Task<DeclaredSchema?> ReadDeclaredSchemaAsync(ConnectorContext context,string objectPath,CancellationToken ct)
    {
        var (owner,name)=ConnectorExtensions.SplitObjectPath(objectPath);
        await using var db=new OracleConnection(BuildConnectionString(context));
        await db.OpenAsync(ct);
        await using var cmd=db.CreateCommand();
        cmd.BindByName=true;
        cmd.CommandTimeout=(int)Math.Max(1,context.Timeout.TotalSeconds);
        cmd.Parameters.Add("owner",OracleDbType.Varchar2).Value=owner;
        cmd.Parameters.Add("table_name",OracleDbType.Varchar2).Value=name;
        cmd.CommandText="""
            SELECT c.column_name,c.data_type,CASE WHEN c.char_used IS NOT NULL THEN c.char_length ELSE c.data_length END,c.data_precision,c.data_scale,c.nullable,
                   cc.comments,tc.comments
            FROM all_tab_columns c
            LEFT JOIN all_col_comments cc ON cc.owner=c.owner AND cc.table_name=c.table_name AND cc.column_name=c.column_name
            LEFT JOIN all_tab_comments tc ON tc.owner=c.owner AND tc.table_name=c.table_name
            WHERE c.owner=:owner AND c.table_name=:table_name ORDER BY c.column_id
            """;
        var columns=new List<DeclaredColumn>();
        string? description=null;
        await using(var r=await cmd.ExecuteReaderAsync(ct))
        {
            while(await r.ReadAsync(ct))
            {
                string? Text(int i)=>r.IsDBNull(i)?null:r.GetString(i);
                int Number(int i,int fallback=0)=>r.IsDBNull(i)?fallback:Convert.ToInt32(r.GetDecimal(i));
                description??=Text(7);
                columns.Add(new(r.GetString(0),r.GetString(1),Number(2,-1),Number(3),Number(4),r.GetString(5)=="Y") { Description=Text(6) });
            }
        }
        if(columns.Count==0) return null;
        var indexes=new Dictionary<string,CatalogIndex>(StringComparer.Ordinal);
        cmd.CommandText="""
            SELECT i.index_name,i.uniqueness,i.status,i.index_type,k.column_name,k.column_position
            FROM all_indexes i JOIN all_ind_columns k ON k.index_owner=i.owner AND k.index_name=i.index_name
            WHERE i.table_owner=:owner AND i.table_name=:table_name ORDER BY i.index_name,k.column_position
            """;
        await using(var r=await cmd.ExecuteReaderAsync(ct))
        {
            while(await r.ReadAsync(ct))
            {
                var key=r.GetString(0);
                if(!indexes.TryGetValue(key,out var index))
                    indexes.Add(key,index=new(key,false,r.GetString(1)=="UNIQUE",false,r.GetString(2)=="UNUSABLE",
                        r.GetString(3).Contains("FUNCTION-BASED",StringComparison.Ordinal) ? "Expression index" : null,[]));
                index.Columns.Add(new(r.GetString(4),Convert.ToInt32(r.GetDecimal(5)),false));
            }
        }
        var constraints=new Dictionary<string,CatalogIndex>(StringComparer.Ordinal);
        var incomplete=new HashSet<string>(StringComparer.Ordinal);
        var foreign=new Dictionary<string,CatalogForeignKey>(StringComparer.Ordinal);
        cmd.CommandText="""
            SELECT c.constraint_name,c.constraint_type,c.status,c.validated,k.column_name,k.position,
                   parent.owner,parent.table_name,pk.column_name
            FROM all_constraints c JOIN all_cons_columns k ON k.owner=c.owner AND k.constraint_name=c.constraint_name
            LEFT JOIN all_constraints parent ON parent.owner=c.r_owner AND parent.constraint_name=c.r_constraint_name
            LEFT JOIN all_cons_columns pk ON pk.owner=parent.owner AND pk.constraint_name=parent.constraint_name AND pk.position=k.position
            WHERE c.owner=:owner AND c.table_name=:table_name AND c.constraint_type IN ('P','U','R')
            ORDER BY c.constraint_name,k.position
            """;
        await using(var r=await cmd.ExecuteReaderAsync(ct))
        {
            while(await r.ReadAsync(ct))
            {
                var key=r.GetString(0);
                var kind=r.GetString(1);
                var disabled=r.GetString(2)!="ENABLED";
                var untrusted=r.GetString(3)!="VALIDATED";
                if(kind=="R")
                {
                    // Insufficient catalog privileges can hide the referenced owner or its ordered columns.
                    if(r.IsDBNull(6)||r.IsDBNull(7)||r.IsDBNull(8)) { incomplete.Add(key); continue; }
                    if(!foreign.TryGetValue(key,out var link))
                        foreign.Add(key,link=new(key,ConnectorExtensions.JoinObjectPath(r.GetString(6),r.GetString(7)),disabled,untrusted,[]));
                    link.Columns.Add(new(r.GetString(4),r.GetString(8)));
                }
                else
                {
                    if(!constraints.TryGetValue(key,out var constraint))
                        constraints.Add(key,constraint=new(key,kind=="P",true,kind=="U",disabled || untrusted,null,[]));
                    constraint.Columns.Add(new(r.GetString(4),Convert.ToInt32(r.GetDecimal(5)),false));
                }
            }
        }
        foreach(var (key,constraint) in constraints) indexes[key]=constraint;
        return new(columns,indexes.Values.ToList(),foreign.Where(entry=>!incomplete.Contains(entry.Key)).Select(entry=>entry.Value).ToList()) { Description=description, ConstraintCoverage=ConstraintCatalogCoverage.VisibleCatalog };
    }
}
