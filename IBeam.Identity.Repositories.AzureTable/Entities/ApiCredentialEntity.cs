using Azure;
using Azure.Data.Tables;

namespace IBeam.Identity.Repositories.AzureTable.Entities;

internal sealed class ApiCredentialEntity : ITableEntity
{
    public string PartitionKey { get; set; } = default!;
    public string RowKey { get; set; } = default!;
    public DateTimeOffset? Timestamp { get; set; }
    public ETag ETag { get; set; }

    public string CredentialId { get; set; } = default!;
    public string TenantId { get; set; } = default!;
    public string DisplayName { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? AgentKey { get; set; }
    public string? AgentDisplayName { get; set; }
    public string AllowedAgentKeysCsv { get; set; } = string.Empty;
    public string KeyPrefix { get; set; } = string.Empty;
    public string SecretHash { get; set; } = string.Empty;
    public string RoleNamesCsv { get; set; } = string.Empty;
    public string RoleIdsCsv { get; set; } = string.Empty;

    /// <summary>JSON array of restrictions. Absent on rows written before 2.18.0, which are unrestricted.</summary>
    public string? RestrictionsJson { get; set; }
    public DateTimeOffset CreatedUtc { get; set; }
    public string? CreatedByUserId { get; set; }
    public DateTimeOffset? ExpiresUtc { get; set; }
    public DateTimeOffset? LastUsedUtc { get; set; }
    public string? LastUsedIp { get; set; }
    public DateTimeOffset? RotatedUtc { get; set; }
    public DateTimeOffset? RevokedUtc { get; set; }
    public string? RevokedByUserId { get; set; }
    public string? RevocationReason { get; set; }
    public bool IsDeleted { get; set; }
}
