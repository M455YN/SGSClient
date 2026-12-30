using Microsoft.Data.SqlClient;
namespace SGSClient.Infrastructure.Server.Services;

public sealed record StartRun(Guid RunId, int Fractions, int ShopSeed = 0, string? FractionMask = null)
{
    // Older clients only sent the number of factions.
    public bool HasValidSelection() => Fractions is >= 1 and <= 5 &&
        (FractionMask is null || FractionMask.Length == 5 &&
         FractionMask.All(c => c is '0' or '1') && FractionMask.Count(c => c == '1') == Fractions);
}
public sealed record Settlement(Guid RunId, bool Pending, int LpBefore, int LpAfter, int CurrentLp);
public sealed record SubmitRun(Guid RunId, int Wins, int Rounds, bool Risk, bool Abandoned,
    string? RoundLog = null, int ShopSeed = 0)
{
    public bool Valid => RunId != Guid.Empty && Wins is >= 0 and <= 12 && Rounds >= Wins &&
        Rounds <= 10000 && (!Risk || Wins >= 10) && (Wins <= 10 || Risk) &&
        (RoundLog == null || RoundLog.Length <= 10000 && RoundLog.All(c => c >= 'A' && c <= 'P'));

    // One character per battle: A + 4 * rows won + rows lost. This is a consistency
    // check of client evidence, not an authoritative simulation of combat.
    public string? ReviewReason(int seed, long elapsedSeconds)
    {
        if (seed == 0 || RoundLog == null) return "legacy";
        if (seed != ShopSeed) return "seed";
        if (RoundLog.Length != Rounds) return "incomplete";
        if (elapsedSeconds < Rounds * 2L) return "duration";
        int wins = 0, lives = 3;
        for (int i = 0; i < Rounds; i++)
        {
            if (lives == 0 || wins == 12 || (wins == 10 && !Risk)) return "after-end";
            int value = RoundLog[i] - 'A';
            int won = value / 4, lost = value % 4;
            if (value is < 0 or > 15 || won + lost > 3) return "rows";
            if (won >= lost) wins++;
            else lives--;
            if (i is 1 or 6 && lives is 1 or 2) lives++;
        }
        if (wins != Wins) return "score";
        bool finished = lives == 0 || wins == 12 || (wins == 10 && !Risk);
        if (finished == Abandoned) return "finish";
        return null;
    }
}

public sealed class RankedRuns(Accounts accounts)
{
    public async Task<StartRun?> Start(int player, StartRun request, CancellationToken ct)
    {
        if(request.RunId==Guid.Empty || !request.HasValidSelection()) return null;
        await using var db=accounts.Open();
        await db.OpenAsync(ct);
        using var tx=db.BeginTransaction(System.Data.IsolationLevel.Serializable);
        using var cmd=db.CreateCommand();
        cmd.Transaction=tx;
        cmd.CommandText="""
            IF NOT EXISTS(SELECT 1 FROM RankedRuns WITH(UPDLOCK) WHERE PlayerId=@p AND Submitted IS NULL)
            AND NOT EXISTS(SELECT 1 FROM RankedRuns WITH(UPDLOCK) WHERE RunId=@r)
            AND (SELECT COUNT(*) FROM RankedRuns WHERE PlayerId=@p AND Started>DATEADD(day,-1,SYSUTCDATETIME())) < 100
                INSERT RankedRuns(RunId,PlayerId,Fractions,ShopSeed,FractionMask) VALUES(@r,@p,@f,@seed,@mask);
            SELECT RunId,Fractions,ISNULL(ShopSeed,0) FROM RankedRuns WHERE PlayerId=@p AND Submitted IS NULL;
            """;
        cmd.Parameters.AddWithValue("@p",player);
        cmd.Parameters.AddWithValue("@r",request.RunId);
        cmd.Parameters.AddWithValue("@f",request.Fractions);
        cmd.Parameters.Add("@mask", System.Data.SqlDbType.VarChar, 5).Value = (object?)request.FractionMask ?? DBNull.Value;
        cmd.Parameters.AddWithValue("@seed",System.Security.Cryptography.RandomNumberGenerator.GetInt32(1,int.MaxValue));
        StartRun? active=null;
        await using (var row=await cmd.ExecuteReaderAsync(ct))
            if (await row.ReadAsync(ct)) active=new(row.GetGuid(0),row.GetInt32(1),row.GetInt32(2));
        tx.Commit();
        return active;
    }

    public async Task<Settlement?> Submit(int player, SubmitRun report, CancellationToken ct)
    {
        if (!report.Valid) return null;
        await using var db = accounts.Open();
        await db.OpenAsync(ct);
        using var tx = db.BeginTransaction();
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.Parameters.AddWithValue("@p", player);
        cmd.Parameters.AddWithValue("@r", report.RunId);
        cmd.CommandText = """
            SELECT Fractions, ShopSeed, DATEDIFF_BIG(second, Started, SYSUTCDATETIME()),
                   Submitted, Wins, Rounds, Risk, Abandoned, RoundLog, Reviewed, LpBefore, LpAfter
            FROM dbo.RankedRuns WITH (UPDLOCK, HOLDLOCK)
            WHERE RunId=@r AND PlayerId=@p;
            """;
        int fractions, seed;
        long elapsed;
        bool duplicate, pending = true;
        int before = 0, after = 0;
        await using (var row = await cmd.ExecuteReaderAsync(ct))
        {
            if (!await row.ReadAsync(ct)) return null;
            fractions = row.GetInt32(0);
            seed = row.IsDBNull(1) ? 0 : row.GetInt32(1);
            elapsed = row.GetInt64(2);
            duplicate = !row.IsDBNull(3);
            if (duplicate)
            {
                if (row.GetInt32(4) != report.Wins || row.GetInt32(5) != report.Rounds ||
                    row.GetBoolean(6) != report.Risk || row.GetBoolean(7) != report.Abandoned ||
                    (row.IsDBNull(8) ? null : row.GetString(8)) != report.RoundLog) return null;
                // Old clients expect a 202 even when replaying a manually reviewed legacy report.
                pending = row.IsDBNull(9) || report.RoundLog == null;
                if (!pending)
                {
                    before = row.GetInt32(10);
                    after = row.GetInt32(11);
                }
            }
        }
        cmd.CommandText = "SELECT LP FROM dbo.Players WITH (UPDLOCK, HOLDLOCK) WHERE Id=@p";
        int current = Convert.ToInt32(await cmd.ExecuteScalarAsync(ct));
        if (!duplicate)
        {
            string? reason = report.ReviewReason(seed, elapsed);
            cmd.Parameters.AddWithValue("@w", report.Wins);
            cmd.Parameters.AddWithValue("@n", report.Rounds);
            cmd.Parameters.AddWithValue("@risk", report.Risk);
            cmd.Parameters.AddWithValue("@ab", report.Abandoned);
            cmd.Parameters.Add("@log", System.Data.SqlDbType.VarChar, -1).Value = (object?)report.RoundLog ?? DBNull.Value;
            cmd.Parameters.Add("@why", System.Data.SqlDbType.VarChar, 32).Value = (object?)reason ?? DBNull.Value;
            cmd.CommandText = """
                UPDATE dbo.RankedRuns SET Wins=@w,Rounds=@n,Risk=@risk,Abandoned=@ab,
                    Submitted=SYSUTCDATETIME(),RoundLog=@log,ReviewReason=@why
                WHERE PlayerId=@p AND RunId=@r AND Submitted IS NULL;
                IF @@ROWCOUNT<>1 THROW 51003,'Run changed',1;
                """;
            await cmd.ExecuteNonQueryAsync(ct);
            if (reason == null)
            {
                before = current;
                after = Score(current, report.Wins, report.Risk, fractions);
                cmd.Parameters.AddWithValue("@before", before);
                cmd.Parameters.AddWithValue("@after", after);
                cmd.CommandText = "EXEC dbo.RofwSettleRun @r,@p,@before,@after";
                await cmd.ExecuteNonQueryAsync(ct);
                current = after;
                pending = false;
            }
        }
        tx.Commit();
        return new Settlement(report.RunId, pending, before, after, current);
    }

    // Manual settlement for anomalous and legacy reports only.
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
