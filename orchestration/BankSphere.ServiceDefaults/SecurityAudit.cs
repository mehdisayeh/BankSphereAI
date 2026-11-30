using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.SqlClient;

namespace BankSphere.ServiceDefaults;

public sealed record SecurityAuditRecord(string? Actor, string Operation, Guid? ResourceId, Guid? CaseId,
    DateTimeOffset Timestamp, string Outcome, string CorrelationId, string? AgentVersion = null,
    Guid? EvidenceOrApprovalId = null);

public sealed record AuditVerification(bool Valid, long Count, string Head);

public interface IAppendOnlySecurityAudit
{
    Task AppendAsync(SecurityAuditRecord record, CancellationToken token);
    Task<AuditVerification> VerifyAsync(CancellationToken token);
}

internal sealed class SqlSecurityAudit(string connectionString, byte[] key, string service) : IAppendOnlySecurityAudit
{
    private static readonly byte[] Genesis = new byte[32];

    public async Task AppendAsync(SecurityAuditRecord record, CancellationToken token)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(token);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(token);
        await using (var prepare = new SqlCommand("""
            DECLARE @lock int;
            EXEC @lock=sys.sp_getapplock @Resource=N'BankSphere.Audit.V1', @LockMode=N'Exclusive',
                @LockOwner=N'Transaction', @LockTimeout=3000;
            IF @lock < 0 THROW 50002, 'Audit writer unavailable.', 1;
            IF OBJECT_ID(N'dbo.security_audit',N'U') IS NULL
                CREATE TABLE dbo.security_audit (
                    position bigint PRIMARY KEY, payload varbinary(max) NOT NULL,
                    previous binary(32) NOT NULL, digest binary(32) NOT NULL);
            """, connection, transaction))
            await prepare.ExecuteNonQueryAsync(token);

        var prior = Genesis;
        long position = 1;
        await using (var read = new SqlCommand("SELECT TOP (1) position,digest FROM dbo.security_audit ORDER BY position DESC", connection, transaction))
        await using (var rows = await read.ExecuteReaderAsync(token))
        {
            if (await rows.ReadAsync(token))
            {
                position = checked(rows.GetInt64(0) + 1);
                prior = rows.GetFieldValue<byte[]>(1);
            }
        }

        var payload = JsonSerializer.SerializeToUtf8Bytes(new { service, record }, JsonSerializerOptions.Web);
        await using var append = new SqlCommand("""
            INSERT INTO dbo.security_audit(position,payload,previous,digest) VALUES (@position,@payload,@previous,@digest)
            """, connection, transaction);
        append.Parameters.AddWithValue("position", position);
        append.Parameters.AddWithValue("payload", payload);
        append.Parameters.AddWithValue("previous", prior);
        append.Parameters.AddWithValue("digest", Sign(position, prior, payload));
        await append.ExecuteNonQueryAsync(token);
        await transaction.CommitAsync(token);
    }

    public async Task<AuditVerification> VerifyAsync(CancellationToken token)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(token);
        await using var command = new SqlCommand("SELECT position,payload,previous,digest FROM dbo.security_audit ORDER BY position", connection);
        await using var rows = await command.ExecuteReaderAsync(token);
        var prior = Genesis;
        long count = 0;
        while (await rows.ReadAsync(token))
        {
            var position = rows.GetInt64(0);
            var digest = rows.GetFieldValue<byte[]>(3);
            if (position != count + 1 || !CryptographicOperations.FixedTimeEquals(prior, rows.GetFieldValue<byte[]>(2))
                || !CryptographicOperations.FixedTimeEquals(digest, Sign(position, prior, rows.GetFieldValue<byte[]>(1))))
                return new AuditVerification(false, count, Convert.ToHexString(prior));
            prior = digest;
            count++;
        }
        return new AuditVerification(true, count, Convert.ToHexString(prior));
    }

    private byte[] Sign(long position, ReadOnlySpan<byte> prior, ReadOnlySpan<byte> payload)
    {
        var data = new byte[8 + prior.Length + payload.Length];
        System.Buffers.Binary.BinaryPrimitives.WriteInt64BigEndian(data, position);
        prior.CopyTo(data.AsSpan(8));
        payload.CopyTo(data.AsSpan(8 + prior.Length));
        return HMACSHA256.HashData(key, data);
    }
}
