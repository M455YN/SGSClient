using Microsoft.Extensions.Configuration;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using SGSClient.Core.DTOs.Rofw;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace SGSClient.Infrastructure.Server.Services;

public sealed class Accounts(IConfiguration config, IPasswordHasher<string> hasher)
{
    internal SqlConnection Open() => new(config.GetConnectionString("RofwDatabase")
        ?? config.GetConnectionString("ROFWConnection") ?? throw new InvalidOperationException("Database not configured"));
    static byte[] Key(string value) => SHA256.HashData(Encoding.ASCII.GetBytes(value));
    readonly string dummy = hasher.HashPassword("", Guid.NewGuid().ToString());
    public static bool ValidName(string name) => name is {Length: >= 2 and <= 13} &&
        Regex.IsMatch(name, @"\A[\p{L}\p{N}_. -]+\z") && name.Trim() == name;

    public async Task<bool> Register(RofwRegisterRequest request, CancellationToken ct)
    {
        if (!ValidName(request.Username) || request.Password is not {Length: >= 12 and <= 128}
            || string.IsNullOrWhiteSpace(request.Password) || request.Email is not {Length: >= 3 and <= 254}
            || !System.Net.Mail.MailAddress.TryCreate(request.Email, out var mail) || mail.Address != request.Email)
            return false;
        var hash = hasher.HashPassword(request.Username, request.Password);
        await using var db = Open();
        await db.OpenAsync(ct);
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Players (Name, Email, [Password], PasswordHash, LP, Face, Synergies, Achievements)
            SELECT @name,@email,'',@hash,0,0,'S','S'
            WHERE NOT EXISTS (SELECT 1 FROM Players WITH (UPDLOCK,HOLDLOCK) WHERE Name=@name OR Email=@email);
            """;
        cmd.Parameters.AddWithValue("@name",request.Username);
        cmd.Parameters.AddWithValue("@email",request.Email);
        cmd.Parameters.AddWithValue("@hash",hash);
        try { return await cmd.ExecuteNonQueryAsync(ct) == 1; }
        catch(SqlException ex) when (ex.Number is 2601 or 2627) { return false; }
    }

    public async Task<RofwLoginResponse?> Login(RofwLoginRequest request, CancellationToken ct)
    {
        if (request.Username is not {Length: > 0 and <= 128} || request.Password is not {Length: > 0 and <= 512}) return null;
        await using var db = Open();
        await db.OpenAsync(ct);
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT Id, PasswordHash FROM Players WHERE Name=@name";
        cmd.Parameters.AddWithValue("@name",request.Username);
        int id = 0;
        string? stored = null;
        await using (var row = await cmd.ExecuteReaderAsync(ct))
        {
            if (await row.ReadAsync(ct) && !row.IsDBNull(1))
            {
                id = row.GetInt32(0);
                stored = row.GetString(1);
            }
        }
        var result = hasher.VerifyHashedPassword(request.Username,stored ?? dummy,request.Password);
        if (result == PasswordVerificationResult.Failed || id <= 0) return null;
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        cmd.Parameters.Clear();
        cmd.CommandText = """
            DELETE FROM GameSessions WHERE ExpiresUtc <= SYSUTCDATETIME();
            INSERT INTO GameSessions(TokenHash,PlayerId,ExpiresUtc)
            SELECT @hash,Id,DATEADD(day,7,SYSUTCDATETIME()) FROM Players WHERE Id=@id AND PasswordHash=@stored;
            """;
        cmd.Parameters.AddWithValue("@hash",Key(token));
        cmd.Parameters.AddWithValue("@id",id);
        cmd.Parameters.AddWithValue("@stored",stored!);
        await cmd.ExecuteNonQueryAsync(ct);
        return await Resolve(token,ct);
    }

    public async Task<RofwLoginResponse?> Resolve(string token,CancellationToken ct)
    {
        if (token.Length != 64 || !token.All(Uri.IsHexDigit)) return null;
        await using var db = Open();
        await db.OpenAsync(ct);
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            SELECT p.Id,p.Name,p.LP,p.Face,p.Synergies,p.Achievements
            FROM GameSessions s JOIN Players p ON p.Id=s.PlayerId
            WHERE TokenHash=@hash AND ExpiresUtc>SYSUTCDATETIME();
            """;
        cmd.Parameters.AddWithValue("@hash",Key(token));
        await using var row = await cmd.ExecuteReaderAsync(ct);
        if (!await row.ReadAsync(ct)) return null;
        return new(row.GetInt32(0),row.GetString(1),row.IsDBNull(2)?0:row.GetInt32(2),
            row.IsDBNull(3)?0:row.GetInt32(3),row.IsDBNull(4)?"S":row.GetString(4),
            row.IsDBNull(5)?"S":row.GetString(5),token);
    }

    public async Task Logout(string token,CancellationToken ct)
    {
        await using var db=Open();
        await db.OpenAsync(ct);
        using var cmd=db.CreateCommand();
        cmd.CommandText="DELETE FROM GameSessions WHERE TokenHash=@hash";
        cmd.Parameters.AddWithValue("@hash",Key(token));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    // Offline administration only. No fallback to plaintext in a running API.
    public async Task Migrate()
    {
        await using var db=Open();
        await db.OpenAsync();
        int count=0;
        while (true)
        {
            using var cmd=db.CreateCommand();
            cmd.CommandText="SELECT TOP 1 Id, Name, [Password] FROM Players WHERE PasswordHash IS NULL AND DATALENGTH([Password])>0 ORDER BY Id";
            int id; string hash;
            await using (var row=await cmd.ExecuteReaderAsync())
            {
                if (!await row.ReadAsync()) break;
                id=row.GetInt32(0);
                hash=hasher.HashPassword(row.GetString(1),row.GetString(2));
            }
            cmd.CommandText="UPDATE Players SET PasswordHash=@hash, [Password]='' WHERE Id=@id AND PasswordHash IS NULL";
            cmd.Parameters.AddWithValue("@hash",hash);
            cmd.Parameters.AddWithValue("@id",id);
            count+=await cmd.ExecuteNonQueryAsync();
        }
        Console.WriteLine($"Migrated {count} accounts.");
    }
}
