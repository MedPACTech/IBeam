# API credential restrictions

An API credential's roles, role IDs and allowed agent keys are **grants**: they answer "what has this key been given?" and they add up. A **restriction** answers the opposite question, "what may this key never reach, whatever it has been given?" It is a ceiling, fixed by whoever manages the key, and it must survive any grant added later.

Restrictions are a separate, typed field on the credential (`Restrictions`), stored, returned and presented apart from roles. They reach the request on their own claim type, which is never read as a grant.

## Decision: IBeam owns restriction semantics, apps own the vocabulary and the enforcement

Recorded 2026-12-15 for IBM-0152, before the model change.

**Question.** Should IBeam define what a restriction value means and how restrictions combine, with the app reading a resolved answer? Or should it carry restriction values as opaque strings that each app interprets?

**Decision.** IBeam defines the **structure and the combination rule**: how restrictions are written, how several of them on one key combine, and what a contradiction or an unreadable value resolves to. The app defines the **vocabulary** (which dimensions exist, what each value means for its data) and does the **enforcement** on its own data path. IBeam resolves; the app reads `ApiCredentialRestrictionSet` and applies it.

**Reasoning.**

1. *Fail-closed conflict resolution is the part every consumer gets subtly wrong.* Bindry's first version had to decide what two contradictory read ceilings mean, and had to make that decision on a hot read path where throwing would turn a bad key into an outage. Choosing "allow everything" on a contradiction would turn it into a breach. Getting this right once, in the framework, with tests, is the point of the card.
2. *A restriction must be presentable as a limit.* If values were opaque, IBeam could only show raw strings, and an admin or auditor could not see that two restrictions cancel each other out. Owning the structure lets IBeam say "this key may read only `private`" or "this key may read nothing in `library-read`".
3. *Composition must be monotone.* Adding a restriction must never widen what a key may reach. That is a property of the combination rule, so the rule cannot be left to each consumer.
4. *IBeam cannot own the vocabulary or the data path.* It does not know what `private` means for Bindry's catalog, and it cannot filter an app's own queries. A ceiling that is checked only at the credential layer would miss REST, export and background paths. The app must apply the resolved ceiling wherever its data is read (Bindry does this in its catalog services so MCP, REST and export all honour it).

**Rejected alternative: opaque strings.** This is simpler for IBeam, but every product would re-derive the conflict rule and would present ceilings as unexplained text. It does nothing to stop a ceiling from being mistaken for a grant if a product decided to carry it as a role.

## The model

A restriction is written as `dimension:value` or `dimension:value1|value2`, for example `library-read:private`.

- **dimension**: the app-defined thing being limited. Letters, digits, `.`, `_` and `-`, starting with a letter or digit, at most 64 characters, case-insensitive.
- **values**: the app-defined values the key is limited to, separated by `|`. Same character rules, at most 64 characters each. Case-insensitive.
- A whole restriction is at most 256 characters, and a credential carries at most 32.

### Resolution rules

For each dimension:

| Restrictions on the key for that dimension | Result |
| --- | --- |
| none | **Unrestricted.** `IsRestricted` is false; `Permits` is true for any value. The app applies no ceiling. |
| one or more | **Restricted to the intersection** of their value sets. `Permits(dimension, v)` is true only if every restriction for that dimension lists `v`. |
| several whose intersection is empty (for example `library-read:private` and `library-read:public`) | **Contradictory: permits nothing.** `IsRestricted` is true, `PermittedValues` is empty, `Permits` is false for every value, and `IsContradictory` is true so it can be shown and logged. |

If any stored restriction cannot be parsed, which should only happen through direct data corruption since writes are validated, the whole set is **unreadable**. `Permits` is then false for every dimension and value, including dimensions the app has never heard of, and `HasUnreadableRestrictions` is true. This fails closed without throwing on the read path.

Resolution never throws and never falls back to "unrestricted" for a dimension that has any restriction.

### What IBeam does and does not do

IBeam **does**:

- validate restrictions on create and update (400 on a malformed value);
- store them separately from roles (`RestrictionsJson` in Azure Table) and return them on `ApiCredentialInfo`, the access context and introspection;
- keep them unchanged by role, access and agent updates. Only a full credential update that includes `restrictions` changes them, and only someone allowed to manage credentials (a human tenant administrator) can make that request. A key cannot manage keys, so the key holder cannot remove its own ceiling;
- emit one `api_restriction` claim per restriction on the key's principal. That claim type is **not** a grant claim type (`CredentialGrantClaims`), so a restriction value can never satisfy a tool's `RequiredScopes`, `RequireApiCredentialScope`, the MCP scope or Identity's permission checks, even if the strings are identical;
- resolve them with `ApiCredentialRestrictions.FromPrincipal(user)` / `ApiCredentialRestrictions.Resolve(record.Restrictions)`.

IBeam **does not**:

- know what any dimension or value means;
- enforce a restriction on the app's data. The app must apply `Permits`/`PermittedValues` in its own data access for every path (API, MCP tools, export, jobs);
- hide MCP tools by restriction on its own. An app that wants that adds an `IAgentToolAccessPolicy` that reads the restriction set (policies are additive since 2.18.0).

A credential with no restrictions emits no `api_restriction` claims and behaves exactly as before.

## Using it

```csharp
// Issuing (credential management, human administrator)
await credentials.CreateAsync(tenantId, new CreateApiCredentialRequest
{
    DisplayName = "Public catalog reader",
    RoleNames = ["API", "api-scope:library"],
    Restrictions = ["library-read:public"]
}, userId, ct);

// Enforcing (app data path)
var ceiling = ApiCredentialRestrictions.FromPrincipal(User);
if (ceiling.IsRestricted("library-read"))
    query = query.Where(item => ceiling.Permits("library-read", item.IsPublic ? "public" : "private"));
```

## Migrating ceilings carried as role names

Before 2.18.0 there was nowhere to put a ceiling, so an app may have encoded one as a role name (Bindry uses `library-read:private` / `library-read:public`). Those keys keep working: their role names, and the role claims made from them, are unchanged.

To move over without breaking issued keys:

1. Set `IBeam:Identity:ApiCredentials:RestrictionRoleNamePrefixes` (for example `["library-read:"]`). A role name with one of these prefixes is then **also** emitted as an `api_restriction` claim. Its role claims are still emitted, so existing readers keep working.
2. Switch the app's reader to `ApiCredentialRestrictions.FromPrincipal`.
3. Re-save each affected key with `Restrictions = ["library-read:private"]` and without the pseudo-role name.
4. Once no stored key carries the pseudo-role name, remove the prefix setting.
