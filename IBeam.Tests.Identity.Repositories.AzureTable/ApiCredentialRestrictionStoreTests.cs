using Azure;
using Azure.Data.Tables;
using IBeam.Identity.Models;
using IBeam.Identity.Repositories.AzureTable.Options;
using IBeam.Identity.Repositories.AzureTable.Stores;
using Microsoft.Extensions.Options;

namespace IBeam.Tests.Identity.Repositories.AzureTable;

/// <summary>
/// IBM-0152: a credential's restrictions are a separate column from its roles. They must survive a
/// real save/reload, stay untouched by role updates, read as unrestricted on rows written before the
/// column existed, and fail closed (not throw, not read as unrestricted) if the stored value is corrupt.
/// </summary>
[TestClass]
public sealed class ApiCredentialRestrictionStoreTests
{
    private const string ConnectionString = "UseDevelopmentStorage=true";
    private static readonly string Prefix = $"R{Guid.NewGuid():N}"[..9];

    [TestInitialize]
    public async Task InitializeAsync()
    {
        await EnsureAzuriteAvailableAsync();
        await Table().CreateIfNotExistsAsync();
    }

    [ClassCleanup]
    public static async Task CleanupAsync()
    {
        try
        {
            await new TableServiceClient(ConnectionString).DeleteTableAsync(TableName);
        }
        catch (Exception)
        {
            // Azurite unavailable or table already gone; nothing to clean.
        }
    }

    [TestMethod]
    public async Task Restrictions_RoundTripSeparatelyFromRoles()
    {
        var store = CreateStore();
        var record = NewRecord(["API", "api-scope:library"], ["library-read:private", "region:eu|us"]);

        await store.CreateAsync(record);
        var reloaded = await store.GetAsync(record.TenantId, record.CredentialId);

        Assert.IsNotNull(reloaded);
        CollectionAssert.AreEquivalent(new[] { "library-read:private", "region:eu|us" }, reloaded!.Restrictions!.ToArray());
        CollectionAssert.AreEquivalent(new[] { "API", "api-scope:library" }, reloaded.RoleNames.ToArray());
    }

    [TestMethod]
    public async Task RoleUpdate_DoesNotChangeRestrictions()
    {
        var store = CreateStore();
        var record = NewRecord(["API"], ["library-read:public"]);
        await store.CreateAsync(record);

        await store.UpdateRolesAsync(record.TenantId, record.CredentialId, [], ["API", "api-scope:workspaces"]);
        var reloaded = await store.GetAsync(record.TenantId, record.CredentialId);

        CollectionAssert.AreEqual(new[] { "library-read:public" }, reloaded!.Restrictions!.ToArray());
    }

    [TestMethod]
    public async Task FullUpdate_ReplacesAndClearsRestrictions()
    {
        var store = CreateStore();
        var record = NewRecord(["API"], ["library-read:public"]);
        await store.CreateAsync(record);

        await store.UpdateAsync(record with { Restrictions = ["library-read:private"] });
        Assert.AreEqual("library-read:private", (await store.GetAsync(record.TenantId, record.CredentialId))!.Restrictions!.Single());

        await store.UpdateAsync(record with { Restrictions = [] });
        Assert.IsEmpty((await store.GetAsync(record.TenantId, record.CredentialId))!.Restrictions!);
    }

    [TestMethod]
    public async Task RowWithoutRestrictionColumn_ReadsAsUnrestricted()
    {
        var store = CreateStore();
        var record = NewRecord(["API"], []);
        await store.CreateAsync(record);

        var raw = await Table().GetEntityAsync<TableEntity>($"TEN|{record.TenantId:D}", $"CRED|{record.CredentialId:D}");
        Assert.IsFalse(raw.Value.ContainsKey("RestrictionsJson"), "Unrestricted credentials must not write the column.");

        var reloaded = await store.GetAsync(record.TenantId, record.CredentialId);
        Assert.IsEmpty(reloaded!.Restrictions!);
        Assert.IsFalse(ApiCredentialRestrictions.Resolve(reloaded.Restrictions).HasRestrictions);
    }

    [TestMethod]
    public async Task CorruptRestrictionColumn_FailsClosedWithoutThrowing()
    {
        var store = CreateStore();
        var record = NewRecord(["API"], ["library-read:public"]);
        await store.CreateAsync(record);

        var corrupt = new TableEntity($"TEN|{record.TenantId:D}", $"CRED|{record.CredentialId:D}")
        {
            ["RestrictionsJson"] = "{not json"
        };
        await Table().UpdateEntityAsync(corrupt, ETag.All, TableUpdateMode.Merge);

        var reloaded = await store.GetAsync(record.TenantId, record.CredentialId);
        var ceiling = ApiCredentialRestrictions.Resolve(reloaded!.Restrictions);

        Assert.IsTrue(ceiling.HasUnreadableRestrictions);
        Assert.IsFalse(ceiling.Permits("library-read", "public"));
        Assert.IsFalse(ceiling.Permits("some-other-dimension", "anything"));
    }

    private static string TableName => $"{Prefix}ApiCredentials";

    private static TableClient Table() => new TableServiceClient(ConnectionString).GetTableClient(TableName);

    private static AzureTableApiCredentialStore CreateStore() => new(
        new TableServiceClient(ConnectionString),
        Options.Create(new AzureTableIdentityOptions { StorageConnectionString = ConnectionString, TablePrefix = Prefix }));

    private static ApiCredentialRecord NewRecord(IReadOnlyList<string> roles, IReadOnlyList<string> restrictions)
        => new(
            Guid.NewGuid(), Guid.NewGuid(), "Restricted key", null, "ibk", "hash",
            roles, [], DateTimeOffset.UtcNow, null, null, null, null, null, null, null, null, false,
            Restrictions: restrictions);

    private static async Task EnsureAzuriteAvailableAsync()
    {
        try
        {
            var service = new TableServiceClient(ConnectionString);
            var probe = service.GetTableClient($"probe{Guid.NewGuid():N}"[..20]);
            await probe.CreateIfNotExistsAsync();
            await probe.DeleteAsync();
        }
        catch (Exception ex) when (
            ex is RequestFailedException or
            InvalidOperationException or
            HttpRequestException or
            AggregateException)
        {
            Assert.Inconclusive("Azurite is not reachable. Start Azurite and re-run tests.");
        }
    }
}
