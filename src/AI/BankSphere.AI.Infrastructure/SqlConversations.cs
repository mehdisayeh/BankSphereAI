using BankSphere.AI.Contracts;
using Microsoft.Data.SqlClient;

namespace BankSphere.AI.Infrastructure;

internal sealed partial class SqlAgentState
{
    internal static string ConversationDescription(int? count) => count switch
    {
        null => "Saved conversation",
        0 => "No messages yet",
        1 => "1 retained message",
        _ => $"{count} retained messages"
    };

    public async Task<ConversationPage> ListAsync(string owner, string search, int offset, int limit, CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await using var command = Command(connection, null, """
            SELECT id,title,message_count,revision,created_at,COALESCE(last_activity,created_at),expires_at
            FROM dbo.ai_sessions
            WHERE owner=@owner AND DATALENGTH(owner)=DATALENGTH(@owner) AND expires_at>@now
              AND (@search=N'' OR CHARINDEX(@search,title COLLATE Latin1_General_100_CI_AS) > 0)
            ORDER BY COALESCE(last_activity,created_at) DESC,id DESC
            OFFSET @offset ROWS FETCH NEXT @take ROWS ONLY
            """, ("owner", owner), ("now", clock.GetUtcNow()), ("search", search), ("offset", offset), ("take", limit + 1));
        await using var rows = await command.ExecuteReaderAsync(token);
        var items = new List<ConversationSummary>(limit);
        while (items.Count < limit && await rows.ReadAsync(token))
            items.Add(new(rows.GetGuid(0), rows.GetString(1), ConversationDescription(rows.IsDBNull(2) ? null : rows.GetInt32(2)),
                rows.GetInt64(3), rows.GetFieldValue<DateTimeOffset>(4), rows.GetFieldValue<DateTimeOffset>(5),
                rows.GetFieldValue<DateTimeOffset>(6)));
        return new(items, await rows.ReadAsync(token) ? offset + limit : null);
    }

    public async Task<bool> TryDeleteAsync(Guid id, string owner, long revision, CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await using var command = Command(connection, null, """
            DELETE dbo.ai_sessions WHERE id=@id AND owner=@owner AND DATALENGTH(owner)=DATALENGTH(@owner)
                AND revision=@revision AND expires_at>@now
            """, ("id", id), ("owner", owner), ("revision", revision), ("now", clock.GetUtcNow()));
        return await command.ExecuteNonQueryAsync(token) == 1;
    }
}
