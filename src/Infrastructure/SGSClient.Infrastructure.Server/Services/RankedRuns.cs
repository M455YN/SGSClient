using Microsoft.Data.SqlClient;
namespace SGSClient.Infrastructure.Server.Services;

public sealed record StartRun(Guid RunId, int Fractions);
public sealed record SubmitRun(Guid RunId, int Wins, int Rounds, bool Risk, bool Abandoned)
{
    public bool Valid => RunId != Guid.Empty && Wins is >=0 and <=12 && Rounds >= Wins &&
        Rounds <= 10000 && (!Risk || Wins >= 10) && (Wins <= 10 || Risk);
}

public sealed class RankedRuns(Accounts accounts)
{
    public async Task<StartRun?> Start(int player, StartRun request, CancellationToken ct)
    {
        if(request.RunId==Guid.Empty) return null;
        await using var db=accounts.Open();
        await db.OpenAsync(ct);
        using var tx=db.BeginTransaction(System.Data.IsolationLevel.Serializable);
        using var cmd=db.CreateCommand();
        cmd.Transaction=tx;
        cmd.CommandText="""
            IF NOT EXISTS(SELECT 1 FROM RankedRuns WITH(UPDLOCK) WHERE PlayerId=@p AND Submitted IS NULL)
            AND NOT EXISTS(SELECT 1 FROM RankedRuns WITH(UPDLOCK) WHERE RunId=@r)
            AND (SELECT COUNT(*) FROM RankedRuns WHERE PlayerId=@p AND Started>DATEADD(day,-1,SYSUTCDATETIME())) < 100
                INSERT RankedRuns(RunId,PlayerId,Fractions) VALUES(@r,@p,@f);
            SELECT RunId,Fractions FROM RankedRuns WHERE PlayerId=@p AND Submitted IS NULL;
            """;
        cmd.Parameters.AddWithValue("@p",player);
        cmd.Parameters.AddWithValue("@r",request.RunId);
        cmd.Parameters.AddWithValue("@f",request.Fractions);
        StartRun? active=null;
        await using (var row=await cmd.ExecuteReaderAsync(ct))
            if (await row.ReadAsync(ct)) active=new(row.GetGuid(0),row.GetInt32(1));
        tx.Commit();
        return active;
    }

    public async Task<bool> Submit(int player, SubmitRun report, CancellationToken ct)
    {
        if(!report.Valid) return false;
        await using var db=accounts.Open();
        await db.OpenAsync(ct);
        using var cmd=db.CreateCommand();
        cmd.CommandText="""
            UPDATE RankedRuns SET Wins=@w,Rounds=@n,Risk=@risk,Abandoned=@ab,Submitted=SYSUTCDATETIME()
            WHERE PlayerId=@p AND RunId=@r AND Submitted IS NULL;
            SELECT COUNT(*) FROM RankedRuns WHERE PlayerId=@p AND RunId=@r AND Wins=@w
                AND Rounds=@n AND Risk=@risk AND Abandoned=@ab;
            """;
        cmd.Parameters.AddWithValue("@p",player);
        cmd.Parameters.AddWithValue("@r",report.RunId);
        cmd.Parameters.AddWithValue("@w",report.Wins);
        cmd.Parameters.AddWithValue("@n",report.Rounds);
        cmd.Parameters.AddWithValue("@risk",report.Risk);
        cmd.Parameters.AddWithValue("@ab",report.Abandoned);
        return (int)(await cmd.ExecuteScalarAsync(ct))! == 1;
    }

    // Only the offline, trusted reviewer can settle results. No HTTP action can call this method.
    public async Task Review(string[] args)
    {
        if(args.Length<3 || !Guid.TryParse(args[1],out var id)) throw new ArgumentException("review RUN_ID reject | approve WINS RISK FRACTIONS");
        bool reject=args[2]=="reject";
        if (!reject && (args.Length!=6 || args[2]!="approve")) throw new ArgumentException("Missing verified result");
        await using var db=accounts.Open();
        await db.OpenAsync();
        using var tx=db.BeginTransaction();
        using var cmd=db.CreateCommand();
        cmd.Transaction=tx;
        cmd.Parameters.AddWithValue("@r",id);
        cmd.CommandText="""
            SELECT r.PlayerId,p.LP,r.Wins,r.Risk,r.Fractions FROM RankedRuns r WITH(UPDLOCK)
            JOIN Players p WITH(UPDLOCK) ON p.Id=r.PlayerId
            WHERE r.RunId=@r AND r.Submitted IS NOT NULL AND r.Reviewed IS NULL
            AND NOT EXISTS (SELECT 1 FROM RankedRuns older WHERE older.PlayerId=r.PlayerId
                AND older.Reviewed IS NULL AND older.Started<r.Started);
            """;
        int player,before,after;
        await using (var row=await cmd.ExecuteReaderAsync())
        {
            if(!await row.ReadAsync()) throw new InvalidOperationException("Run unavailable or out of order");
            player=row.GetInt32(0);before=row.GetInt32(1);after=before;
            if(!reject)
            {
                int wins=int.Parse(args[3]),fractions=int.Parse(args[5]);
                bool risk=bool.Parse(args[4]);
                if(row.GetInt32(2)!=wins || row.GetBoolean(3)!=risk || row.GetInt32(4)!=fractions)
                    throw new InvalidOperationException("Report differs from verified result");
                after=Score(before,wins,risk,fractions);
            }
        }
        cmd.Parameters.AddWithValue("@p",player);
        cmd.Parameters.AddWithValue("@old",before);
        cmd.Parameters.AddWithValue("@new",after);
        cmd.CommandText="""
            UPDATE Players SET LP=@new WHERE Id=@p AND LP=@old;
            IF @@ROWCOUNT<>1 THROW 51000,'LP changed',1;
            UPDATE RankedRuns SET LpBefore=@old,LpAfter=@new,Reviewed=SYSUTCDATETIME() WHERE RunId=@r AND Reviewed IS NULL;
            IF @@ROWCOUNT<>1 THROW 51001,'Already reviewed',1;
            """;
        await cmd.ExecuteNonQueryAsync();
        tx.Commit();
        Console.WriteLine($"Settled {id}: {before} -> {after}");
    }

    public static int Score(int lp,int wins,bool risk,int fractions)
    {
        if(lp<0 || wins is <0 or >12 || fractions is <1 or >5) throw new ArgumentOutOfRangeException();
        int[] rewards={5,8,12,17,23,30,38,47,57};
        int index=Math.Min(wins,10)-Math.Min(lp/300+2,4);
        float change=index>=0? rewards[index] : -rewards[-index-1];
        if(wins>=10) change*=1.5f;
        if(wins==12) change*=2; else if(risk) change*=.5f;
        if(change>0) change+=change/30*fractions;
        if(lp>900) change*=change>0?.9f:1.1f;
        if(lp>1200) change*=change>0?.9f:1.1f;
        if(lp>1500) change*=change>0?.7f:1.3f;
        return Math.Max(lp-lp%300,checked(lp+(int)change));
    }
}
