# Changelog

## 2.18.0 - Unreleased

Minor release with documented behaviour changes. Read `docs/releases/2.18.0.md` before upgrading.
Apps can now narrow a credential's access without reimplementing IBeam's checks or depending on its
implementation types.

- **Enforceable scope catalog (IBM-0153).** One public grant matcher, `IBeam.Ai.CredentialGrantClaims`,
  used by the MCP route, agent tools and the new `RequireApiCredentialScope` /
  `AddApiCredentialScopePolicy` route helpers. The two drifted claim-type lists are reconciled (the
  MCP route now also reads `permission`/`permissions`). A startup check reports app-registered catalog
  entries that no endpoint policy requires (`UnenforcedScopeHandling`: Warn by default, Fail, Ignore).
- **Additive agent-tool policies (IBM-0151).** `AgentMcpService` consults every registered
  `IAgentToolAccessPolicy` and denies if any denies; the default required-scope check always runs and
  registration order no longer matters. *Behaviour change:* registering your own policy no longer
  replaces the default. Apps that wrapped the default keep working.
- **Typed credential restrictions (IBM-0152).** Ceilings such as `library-read:private`, stored and
  returned separately from roles and carried as `api_restriction` claims that can never satisfy a grant.
  IBeam resolves them fail-closed (per-dimension intersection; contradiction or unreadable data permits
  nothing). An opt-in `RestrictionRoleNamePrefixes` bridge migrates ceilings stored as role names.
  *Upgrade every host that writes the credential table before assigning restrictions.*



IBeam 2.17.0 extends the Management API with ownership safety, independently authorized
commercial and app operations, tenant export/purge hooks, committed membership events,
safe transport telemetry and bounded invitation bulk revocation. Related packages remain
one .NET 10 release train; align all IBeam package references at **2.17.0**.

## Highlights

- Independent last-owner and last-administrator protection, policy-bound role replacement,
  authoritative owner lookup and atomic ownership transfer with exact versions and durable receipts.
- A typed registered-operation catalog and shared signed target sender. Fixed routes, schema
  fingerprints, live person/app/machine grants and separate support/customer realms remain enforced.
- Explicit licence read/suspend/restore and seat read/assign/unassign operations replace borrowed
  tenant-status and membership permissions. Native eligibility, capacity and all-writer fencing apply.
- Optional asynchronous tenant export and recoverable tenant purge. Apps implement their own data
  inventory and hooks; support receives safe progress/coverage metadata. Export delivery belongs to
  the authenticated customer. Purge preflight and confirmation bind the person, inventory and native
  version, preserve original unknown outcomes and require native/app access and write fences.
- Durable native membership/role/ownership events with at-least-once delivery, bounded retries and
  dead-letter handling. App projections deduplicate original IDs and reconcile current native state
  behind their app write fence; delivery alone does not prove projection completion.
- Metadata-only registered-operation audit and completion telemetry, including original operation
  IDs on uncertain writes. No keys, request/response bodies or provider exception text are exported.
- Independently granted `management.invites.bulk-revoke` freezes 1–50 native invitations and exact
  versions into a durable batch. Bounded work, acceptance races, per-item outcomes and read-only
  receipts preserve safe same-intent recovery without sending invitation mail.
- Package-only Management bootstrap with Development Swagger UI, accurate loaded-package version,
  optional portal composition and updated frontend migration instructions. Repeated synthetic setup
  preserves passwords, keys and changed/revoked access. The three-app running demo remains native
  Identity/ownership; lifecycle hooks are demonstrated by isolated synthetic integration fixtures.

## New optional packages

- `IBeam.Management.Licensing`
- `IBeam.Management.Operations.Target.Api`
- `IBeam.Management.TenantData.Target.Services`
- `IBeam.Management.TenantData.Target.Api`
- `IBeam.Management.TenantData.Identity`

Existing diagnostics-only and Identity-only compositions remain supported. Upgrading a package
does not enable a lifecycle endpoint, install a consumer data adapter or widen any existing grant.

## Upgrade and activation

1. Update related framework packages together to 2.17.0. The bootstrap project already pins this
   version and restores NuGet.org packages unless an explicit local validation feed is supplied.
2. Deploy compatible conditional native stores and every participating request/write fence before
   enabling mutation capabilities. Custom providers must implement their declared durable protocols;
   missing/incompatible adapters fail closed. Preprovision dedicated tables and retain protection keys.
3. Migrate existing owner metadata through trusted native setup, using immutable owner-role
   definitions and the chosen single/multiple-owner policy. Never infer ownership from the deprecated
   `Tenants.OwnerUserId`, widen a provisioning policy to transfer owners or delete persisted guards.
4. Explicitly configure target enabled operations, backend credentials, support app assignments and
   delegation ceilings. Licence, seat, owner-transfer, export, purge and bulk-revoke grants are distinct.
5. Implement app-owned exporter/purger/delivery/projection hooks and durable stores for the app's
   actual inventory. The synthetic samples are not production Qurvia data adapters. Export adds no
   support download endpoint; tenant purge does not imply deletion of shared global user identities.
6. Preserve exact `If-Match`, original body/idempotency key and returned operation IDs/Locations after
   uncertain writes. Polling reads receipts only. Purge requires explicit human confirmation; trusted
   recovery must resume its original durable job. Retained/excluded coverage remains visible.
7. Replace duplicate app-route signing with `IManagementTargetOperationSender` only after typed,
   allowlisted app descriptors and handlers are installed. Keep approved HTTPS/DNS/TLS policy.

See [the frontend and lifecycle handoff](../management/lifecycle-consumer-handoff.md),
[ownership migration](../management/ownership-consumer-migration.md),
[registered dispatch](../management/registered-operation-dispatch.md),
[tenant export](../management/tenant-export.md), [tenant purge](../management/tenant-purge.md),
[events](../management/membership-lifecycle-events.md),
[projections](../management/membership-projections.md) and
[bulk revoke](../management/bulk-invitation-revocation.md).

## Validation and release scope

The implementation epic completed **29 cards across seven features, 165 points**. Feature-completion
validation passed **1,785 checks in 12 fresh generated-NuGet-only suites**, 38 dependency packages,
24 inspected Management packages, an isolated two-target smoke, real support/customer MFA and
three-app ownership/enterprise workflows, and 45 new host/Swagger/optional-route checks.

The stable release adds versioned release-train packing, required main CI and a fresh public-feed
restore/build verification. Package manifests/checksums and validation evidence accompany the release.
Publishing framework packages does not deploy a consuming API/frontend or execute production
export, purge, ownership transfer or invitation changes. Those remain app-owned rollout actions.

## 2.16.0 - 2026-10-20

IBeam 2.16.0 adds tenant and customer user management for enterprise onboarding through the Management API. Support users can administer their assigned applications while customer authentication, invitation acceptance and tenant data remain owned by each application backend.

### Highlights

- Two new optional packages: `IBeam.Management.Identity.Target.Api` and `IBeam.Management.Identity.Target.Services`.
- Scoped tenant, customer membership and invitation directories, with bounded queries and protected continuation tokens.
- Enterprise onboarding with a first administrator invitation, target-owned role and onboarding policy discovery, durable progress and optional consumer initialization.
- Tenant creation, conditional rename and enable/disable; invitation-based customer provisioning, resend and revoke; membership status and role administration with last-administrator protection.
- Durable idempotency receipts, conditional versions, reconciliation of uncertain outcomes and metadata-only audit records. Invitations are accepted by verified customer accounts through native Identity.
- Live tenant and membership access enforcement for customer requests and refreshes, and trusted self-service/support-provisioned tenant provenance.
- A portable, NuGet-only Management API bootstrap with three synthetic customer backends, real support/customer MFA, startup scripts and a frontend agent handoff prompt.

### Upgrade and integration

- Keep related IBeam packages aligned at **2.16.0**. Packages target **.NET 10**.
- Register the optional target packages in each customer Identity backend and the corresponding portal services/endpoints in the management host. Configure separate support and customer identity realms, target trust, machine capabilities and support app assignments before enabling customer operations.
- Install native customer tenant/membership access enforcement before advertising status or membership management capabilities. Custom stores must implement the required conditional administration contracts; unsupported capabilities remain unavailable.
- Customer onboarding uses invitations and customer-owned acceptance. It does not give support users customer sessions or access to business tables. Billing, Licensing and Credits remain optional.
- Existing `AddIBeamIdentityApi` registration remains available. Hosts providing their own `IIdentityCommunicationSender` may register it first and use `AddIBeamIdentityApiWithCommunicationSender`.
- The bootstrap pins 2.16.0 and can restore published packages from NuGet.org. A local package feed remains optional for validation. The frontend connects to the running Management API.
- See the [bootstrap](https://github.com/MedPACTech/IBeam/tree/v2.16.0/samples/Management.Bootstrap), [frontend handoff](https://github.com/MedPACTech/IBeam/blob/v2.16.0/samples/Management.Bootstrap/docs/baseline-app-prompt.md), and [management guides](https://github.com/MedPACTech/IBeam/tree/v2.16.0/docs/management).

### Validation

- Completed IBM-0098 through IBM-0117: 20 cards across eight features, 104 points.
- Feature-completion validation passed 1,076 NuGet-only regression checks, seven temporary-host checks, and live support/customer MFA and enterprise onboarding smoke tests, including restart and access-revocation checks.
- Release package validation results and package checksums are supplied with the release artifacts.


## 2.15.0 - 2026-10-16

IBeam 2.15.0 introduces the Management API packages for a support portal that can manage access to multiple applications and read IBeam system errors and operational logs.

### Added

- Eight new packages: `IBeam.Management`, `IBeam.Management.Services`, `IBeam.Management.Api`, `IBeam.Management.Diagnostics.Api`, `IBeam.Management.Repositories.AzureTable`, `IBeam.Management.Identity.Services`, `IBeam.Management.Identity.Api`, and `IBeam.Management.Secrets.AzureKeyVault`.
- Isolated support identity with MFA, invitation onboarding, session revocation, and either a separate storage account or a distinct management realm in an existing account.
- Organization-scoped application registration, verified backend connections, backend-only secret references, and support-user assignments to one or many applications. One support session can select among its authorized applications.
- Read-only system error and operational log endpoints with independent machine-credential capabilities, bounded queries, protected paging and record identifiers, and live access checks.
- Metadata-only management auditing and explicit diagnostic source isolation. Management diagnostics do not expose tenant business tables or customer audit records.
- Independent error and log sanitization settings under `IBeam:Management:Diagnostics:{Errors|Logs}:Sanitization:Enabled`. Sanitization defaults to enabled. Explicitly disabling it is supported only for recognized non-Production host and deployment environments; the response labels raw fields in `unsanitized`.
- Deployment, source-isolation, and sanitization guides, plus a package-only consumer example and repeatable package validation script.

### Fixed

- Pinned the Entity Framework adapter's transitive `System.Security.Cryptography.Pkcs` dependency to **9.0.21**, addressing [GHSA-846f-f764-76mx](https://github.com/advisories/GHSA-846f-f764-76mx) and [GHSA-2fmv-rv2c-59x7](https://github.com/advisories/GHSA-2fmv-rv2c-59x7).
- Aligned RC NuGet publishing with the existing production trusted-publisher environment.
- Completed password MFA authentication now includes the `amr=mfa` claim used by support-session enforcement.
- Removed app-specific values and a committed communication credential from the example Identity API configuration. Supply deployment values through configuration and a secret store.

### Upgrading

- Keep related IBeam NuGet packages aligned at **2.15.0**. Packages target **.NET 10**.
- Management features are opt-in. Register the portal packages in the management host and diagnostics packages in each application backend. Configure isolated identity/storage, deployment-bound credentials, source ownership, secret references, and user assignments before enabling access.
- Keep sanitization enabled in Production. The explicit non-Production raw mode does not widen source access, credential capabilities, or application assignments.
- The standalone portal host/UI and the `IBeam.Admin.API` rename/deployment remain separate consumer work.
- See [deployment and handoff](https://github.com/MedPACTech/IBeam/blob/v2.15.0/docs/management/deployment-and-handoff.md), [diagnostic source isolation](https://github.com/MedPACTech/IBeam/blob/v2.15.0/docs/management/diagnostic-source-isolation.md), and [diagnostic sanitization](https://github.com/MedPACTech/IBeam/blob/v2.15.0/docs/management/diagnostic-sanitization.md).

### Validation

- Development build, test, pack, and development package publishing passed on commit `206fbd5`.
- Management and shared-component regression matrix: **756 passed, 0 failed, 0 skipped**, using private Table fixtures.
- Package-only two-application consumer validation passed, including inspection of all eight new packages and a generated dependency feed of 20 packages.

Management API epic: IBM-0078 through IBM-0097; 20 completed cards across 10 features, 107 points.

## 2.14.0 - 2026-09-28

Three security fixes with one theme: **configuration now means what it says.** All three are breaking for apps that configure the affected settings; apps that configure nothing are unaffected.

### Security

- Configuration can now **narrow** `IBeam:Identity:AccessControl` role and permission lists, not only widen them. `IConfiguration.Bind` adds to a collection rather than replacing it, so every list on `IBeamAccessControlOptions` — which defines who is an owner or an administrator — kept its built-in names no matter what an app configured. An app that set `AdminRoleNames` to `["RegionalAdmin"]` in order to restrict administrator access still treated anyone holding a role named `Administrator` or `Admin` as an administrator, with no warning that its configuration had not taken effect.
- OAuth clients configured with explicit `AllowedGrantTypes` no longer silently also allow `authorization_code`. A client registered for the device-code grant alone previously permitted both.
- **Tenant invite links are restricted to an allowlist of origins.** `DefaultTenantInviteUrlBuilder` built the "Accept invitation" link from whatever `RedirectUrl` the caller supplied, with no validation, so anyone who could create an invite could send a genuine, app-branded invitation whose button opened a site of their choosing. Separately and independently, `DefaultTenantInviteMessageFactory` copied caller-supplied `Metadata` over its own values, so `metadata: { "inviteUrl": "https://evil.example" }` replaced the link even when the redirect URL was valid — and because that dictionary was case-sensitive, `InviteUrl` reached the template model alongside `inviteUrl`. Both paths are closed.

### Changed

- **Breaking for apps that configure access-control lists.** If your app both configures a list under `IBeam:Identity:AccessControl` and relies on IBeam's built-in values still being present, add those values to your configuration explicitly. The lists: `OwnerRoleNames`, `AdminRoleNames`, `ApplicationRoleNames`, `TenantManagementPermissionNames`, `TenantUserManagementPermissionNames`, `TenantRoleManagementPermissionNames`, `TenantAccessControlManagementPermissionNames`, `ApiCredentialManagementPermissionNames`, `OAuthClientManagementPermissionNames`, `AuthAttemptManagementRoleNames`, `AuthAttemptManagementPermissionNames`, `AccessLevels`.
- **Breaking for apps that configure OAuth client grant types.** A configured `AllowedGrantTypes` now means exactly those grants. An app relying on the implicit `authorization_code` alongside its configured grants must list it.
- **Breaking for apps that send tenant invites.** Configure `IBeam:Identity:Invites:Links:DefaultAcceptUrl` with your invite accept page, and list your front-end origins under `AllowedOrigins`. The previous hardcoded `https://localhost:3000/invites/accept` fallback is gone — an app that sends an invite without configuring a destination now fails with a message naming the setting.
- An OAuth client that specifies no grant types in configuration continues to default to `authorization_code`, per RFC 7591 §2. Registering a client programmatically or through the administration API with an explicitly empty grant list is still rejected — configuration cannot express an empty list, but a caller can, and meaning it should not silently earn a grant.

### Added — invite link control

```jsonc
"IBeam:Identity:Invites:Links": {
  "AllowedOrigins": [ "https://app.example.com" ],  // exact scheme://host[:port], no wildcards
  "DefaultAcceptUrl": "https://app.example.com/invites/accept",
  "AcceptPath": "/invites/accept",                  // discards the caller's path on an allowed origin
  "OnDisallowed": "Fallback"                        // or "Reject" to refuse the invite
}
```

Configurable in code as well, which is the point rather than a convenience — `AddIBeamTenantInviteLinks`'s delegate runs *after* configuration binding, so an app can build the allowlist from its own CORS origins rather than repeating them:

```csharp
services.AddIBeamTenantInviteLinks(o =>
{
    foreach (var origin in myCorsOrigins) o.AllowedOrigins.Add(origin);

    // For rules a list cannot express — per-tenant custom domains, preview environments.
    // Consulted only after the allowlist says no, and only for a structurally valid URL.
    o.IsAllowed = (uri, invite) => uri.Host.EndsWith(".preview.example.com");
});
```

`ITenantInviteLinkPolicy` is `TryAddScoped`, so it can be replaced outright. `AllowAnyOrigin()` restores the pre-2.14.0 behaviour deliberately and logs a warning each time it is used.

Do not populate `AllowedOrigins` from a CORS wildcard. An app trusting `*.example-hosting.net` for CORS is trusting every tenant of that host.

### Upgrading

1. **Access control.** Search `appsettings*.json` for `IBeam:Identity:AccessControl`. If you configure any of the listed lists, that list is now exactly what you wrote — add back any IBeam default you were relying on.
2. **OAuth grants.** Search for `AllowedGrantTypes`. If a client configures it and also expects `authorization_code`, add it.
3. **Invites.** If your app sends tenant invites, configure `DefaultAcceptUrl` and `AllowedOrigins` before deploying. This one fails loudly rather than silently, so it will be obvious — but it will be obvious at the moment someone sends an invite.
4. Apps that configure none of the three need no changes.

The direction of the access-control change matters: before this release, configuration could only ever **grant more** access than it appeared to. An app unknowingly relying on the old behaviour will find access narrowing on upgrade rather than widening — a failure that is visible, not silent.

### Why a minor version

Three breaking changes would ordinarily argue for a major bump. Released as a minor because the blast radius is bounded: each one affects only apps that configure the specific setting involved. Anyone who does should read Upgrading rather than treating this as routine.

### Validation

Verified on the released commit (`d128420`), not on a development branch:

- **676 tests passed across 31 suites, 0 failed, 1 skipped.**
- New coverage that binds options from `IConfiguration` and asserts the bound values equal exactly what was configured — the gap that let the first two bugs survive: `AccessControlOptionsConfigurationTests`, `OAuthAuthorizationServerOptionsTests`, `TenantInviteLinkPolicyTests`.
- The invite tests were checked against the unfixed code: reverting the URL builder fails 1, reverting the metadata merge order fails 2. One test gates the wiring specifically, because the policy tests alone would have passed with a correct policy that nothing used.

### Known consumers

- **Bindry** has already adapted to the access-control change (`BIND-0214`), and carries its own app-level invite-link fix (`BIND-0124`) which it can now delete in favour of registering IBeam's policy with its real CORS origins. It is pinned to `IBeamVersion 2.12.2`, so bumping crosses `2.12.3`, `2.13.0`, `2.13.1` and this release together.
- Every other IBeam consumer should be checked against the Upgrading steps. IBeam is the shared identity layer across seven-plus products, and this release touches who counts as an administrator and where invite emails point.

---

**IBM-0068** · **IBM-0072** · **IBM-0073**


## 2.9.45 - 2026-08-10

### Added
- Added provider-neutral public checkout, pending purchases, hosted-checkout gateway contracts, verified webhook normalization, and an optional Stripe adapter.
- Added paid-purchase fulfillment with stable GUID license keys, pre-Identity claim onboarding, one-license seat policies, provider migration, and durable Azure Table commerce stores.
- Added tenant-scoped commerce administration endpoints for redacted inspection, failed-event retry, fulfillment retry, claim rotation, and idempotent manual correction.
- Added end-to-end commerce coverage for anonymous three-seat purchase, payment replay, Identity claim, first-seat assignment, failed payment, cancellation, and provider portability.

### Changed
- Billing purchases now transition idempotently from fulfilled to claimed and bind to the verified tenant and buyer.
- Multi-user licenses use three as the minimum total seat count while individual licenses remain one license with one seat.
- Provider migrations preserve the internal subscription, license key, assignments, and binding history while allowing one active provider binding.

### Security
- Webhook state changes require provider-adapter signature verification over the raw payload.
- Public status and administration projections omit secrets, claim hashes, provider payload references, and unnecessary buyer PII.
- Commerce recovery requires tenant-scoped administrative access, reasons, audit integration, and correction idempotency.

### Documentation
- Added the commerce integration guide with API DTOs, sequence diagrams, lifecycle policies, provider migration, and security guidance.
- Added a Qurvia API and frontend implementation prompt for the complete purchase, onboarding, licensing, seat, administration, and provider migration experience.

### Validation
- Billing tests: 88 passed.
- Licensing tests: 54 passed.
- Full solution build completed with zero errors.

## 2.9.0 - 2026-07-21

### Added
- Added tenant invite list filtering for status, active-only pending invites, and audit-friendly include/exclude switches for expired, redeemed, and revoked invite records.
- Added a combined tenant user directory endpoint that can return active tenant users, pending invite rows, disabled users, or pending-only invite views for admin user-management screens.
- Added tenant admin user provisioning APIs and services to create or link identity users, attach tenant memberships, grant roles, apply access grants, invoke user extension hooks, and optionally send setup invites.
- Added password setup invite support so provisioned email/password users can set their own password through invite acceptance.

### Changed
- Tenant invite listing now supports effective expiration filtering without purging invite records.
- User extension context now includes the `admin-provisioned` operation for consuming apps that create or update app-owned profile rows during admin provisioning.
- Identity API documentation now describes invite filtering, user directory, admin provisioning, password setup, and the IBeam/app profile data boundary.

### Tests
- Added service and API coverage for invite filtering, user directory composition, admin provisioning, and password setup invite acceptance.

## 2.6.0 - 2026-07-20

### Breaking
- AccessControl is now the canonical path for resource grants, permission-role maps, and service-operation permission rules. Identity-owned access-control implementations are considered legacy and should be re-engineered to consume `IBeam.AccessControl` instead of maintaining parallel stores and models.
- Legacy Identity access-control compatibility is intentionally deferred to a later version because current IBeam consumers are internal.
- `IBeam.Identity.Repositories.AzureTable` no longer owns or creates `AccessGrants` or `PermissionRoleMaps`; those tables are owned by `IBeam.AccessControl.Repositories.AzureTable`.
- API credential resource grants now use the canonical AccessControl subject type `api-credential`.

### Added
- Added Azure Table stores in `IBeam.AccessControl.Repositories.AzureTable` for:
  - `IResourceAccessStore`
  - `IPermissionRoleMapStore`
  - `IServiceOperationPermissionStore`
- Added standalone AccessControl API endpoints for permission-role map management under `/api/tenants/{tenantId}/access-control/permission-maps`.

## 2.0.68 - 2026-06-22

### Fixed
- Fixed API credential management authorization to recognize tenant and role claim aliases produced by JWT validation, including `tenant_id`, Microsoft tenant-id URI claims, `roles`, `ClaimTypes.Role`, and JSON-array role values.

### Tests
- Added API credential controller authorization tests for mapped tenant claims, `Administrator`, `Owner`, and array-shaped role claims.

## 2.0.67 - 2026-06-22

### Fixed
- Fixed API credential key parsing when the random base64url secret begins with `_`, which could cause valid API keys to fail authentication intermittently.

### Tests
- Added a regression test that verifies API credential parsing preserves leading-underscore secrets.

## 2.0.66 - 2026-06-22

### Added
- Tenant API credential framework across Identity packages:
  - API credential contracts, models, options, validators, principal factory, service, and authenticator.
  - API-key authentication scheme for `X-API-Key` and `Authorization: ApiKey ...`.
  - API credential management endpoints in `IBeam.Identity.Api`.
  - API credential introspection endpoint for trusted internal validation workflows.
  - Azure Table `ApiCredentials` store and schema registration.
- Tests for API credential creation, hash-only storage, authentication, role claim emission, revocation, invalid hash handling, unsafe role denial, and management authorization.

### Documentation
- Expanded root README with API credential endpoints, authentication headers, emitted claims, and role-rule guidance for services/APIs.
- Updated Azure Table identity README with the `ApiCredentials` table.

## 2.0.12 - 2026-06-22

### Changed
- Azure Table tenant roles now default to the `Roles` table instead of `TenantRoles`.
- The `TenantRolesTableName` option is still available so existing deployments can keep using `TenantRoles` or another configured table name.

### Documentation
- Added tenant role endpoint guidance to the root README.
- Added API credential implementation prompt guidance for IBeam-based applications.
- Updated Azure Table identity README table-set documentation to reference the `Roles` default.

### Validation
- `dotnet build IBeam.Identity.Repositories.AzureTable\IBeam.Identity.Repositories.AzureTable.csproj --no-restore` passed.

## 2.0.11 - 2026-05-14

### Added
- Permission catalog + mapping management surface in identity:
  - `IPermissionCatalogProvider` + `ExposedPermission`
  - `PermissionCatalogProvider` (discovers permissions from attributes + configuration)
  - `PermissionCatalogBuilder` + `AddIBeamIdentityPermissionCatalog(...)`
  - `PermissionMappingsController` endpoints in `IBeam.Identity.Api`
- Role management options model and wiring:
  - `RoleManagementOptions` (`IBeam:Identity:RoleManagement`)
  - role mutation gates in `RolesController`

### Changed
- OTP auto-provision policy is now controlled in core OTP flow (not app wrappers) by:
  - `IBeam:Identity:Otp:AllowAutoProvisionForUnknownUser`
- `StartOtp` behavior:
  - when `true`, unknown destinations are allowed
  - when `false`, unknown destinations are blocked with `Unauthorized`
  - blocked action audit event: `auth.startotp.blocked_unknown_user`
- `CompleteOtp` behavior:
  - when `true`, unknown user flow may auto-provision on successful OTP verify
  - when `false`, any auto-provision path is blocked with `Unauthorized`
  - blocked action audit event: `auth.completeotp.blocked_auto_provision`
- OTP auto-provision defaults when setting is omitted:
  - `Development`: `true`
  - `Test` and `Production`: `false`
  - explicit config override always wins, including env var
    - `IBeam__Identity__Otp__AllowAutoProvisionForUnknownUser=true|false`
- Permission configuration options extended with catalog entries:
  - `IBeam:Identity:PermissionAccess:Catalog`

### Tests
- Added OTP behavior tests for blocked unknown-user start/complete flows.
- Added OTP options default/override tests for environment-sensitive defaulting.
- Added API/service tests around permission catalog/mappings and role-management gates.

### Validation
- `dotnet test IBeam.Tests.Identity.Services/IBeam.Tests.Identity.Services.csproj` could not run in this environment due restricted outbound NuGet access (`NU1301` to `api.nuget.org` / `nuget.pkg.github.com`).

## 2.0.10 - 2026-03-24

### Added
- Open-source governance and policy docs:
  - `LICENSE` (Apache-2.0)
  - `LICENSE-COMMERCIAL.md` (draft commercial add-on terms)
  - `NOTICE`
  - `CONTRIBUTING.md`
  - `CODE_OF_CONDUCT.md`
  - `SECURITY.md`
- Open-source program docs:
  - `docs/open-source-checklist.md`
  - `docs/github-repo-profile.md`
  - `docs/release-strategy.md`
  - `docs/release-notes-template.md`
  - `docs/licensing.md`
  - `docs/landing-page-plan.md`
- CI/CD workflow scaffolding:
  - `.github/workflows/ci.yml`
  - `.github/workflows/publish-prerelease-gpr.yml`
  - `.github/workflows/publish-nuget-release.yml`
- NuGet packaging baseline enhancements:
  - shared package metadata defaults in `Directory.Build.props`
  - shared package icon (`docs/assets/ibeam-icon.png`) for packable projects
- New storage package family and tests:
  - `IBeam.Storage.Abstractions`
  - `IBeam.Storage.AzureBlobs`
  - `IBeam.Storage.FileSystem`
  - `IBeam.Storage.S3`
  - storage unit tests for AzureBlobs/FileSystem/S3
- New optional service logging package and tests:
  - `IBeam.Services.Logging`
  - repository/logger audit sink tests

### Changed
- Root `README.md` rewritten with:
  - framework narrative introduction
  - extension/plugin architecture messaging
  - OSS and contribution guidance
  - badges for CI, NuGet, license, and releases
- `IBeam.Services` and `IBeam.Services.AutoMapper` upgraded to `AutoMapper 16.1.1`.
- `IBeam.Storage.S3` upgraded to `AWSSDK.S3 4.0.19.1`.
- OTP persistence hardening and channel propagation:
  - fixed Azure Table OTP `CreatedAt` out-of-range write path
  - persisted OTP channel end-to-end (`SenderChannel`) in challenge storage mapping

### Validation
- `dotnet build IBeam.sln -c Release` passed.
- `dotnet test IBeam.sln -c Release` passed.
- `dotnet list IBeam.sln package --vulnerable --include-transitive` reports no vulnerable packages.
- `dotnet pack IBeam.sln -c Release -o artifacts/packages` succeeded.
- Local package smoke-install validated via `_tmp_pkg_smoke` project against packed artifacts.

### Operational Notes
- NuGet.org publish workflow is ready, but direct publish requires `NUGET_API_KEY`.
- GitHub repository About/topics settings are prepared in `docs/github-repo-profile.md` and require manual UI apply.

## 2.0.4 - 2026-03-06

### Added
- Service operation policy framework in `IBeam.Services`:
  - `ServiceOperation` enum
  - `ServiceOperationPolicyAttribute`
  - `ServicePolicyOptions`
  - `IServiceOperationPolicyResolver` + default resolver
  - `AddIBeamServicePolicies(...)` DI registration extension

### Changed
- `BaseServiceAsync<TEntity, TModel>` and `BaseService<TEntity, TModel>` now resolve operation access using policy precedence:
  1. Service class attributes (`[ServiceOperationPolicy(...)]`)
  2. Configured policy options (`IBeam:Services:Policies`)
  3. Existing in-class `Allow*` defaults (fallback)

### Documentation
- Updated `IBeam.Services` docs:
  - `README.core.md`
  - `README.abstractions.md`
- Added policy configuration examples and precedence guidance.

### Migration Notes
- No breaking change required for existing services.
- Existing `Allow*` overrides continue to work when no attribute/config policy is set.
- To opt into config policies, use:

```json
{
  "IBeam": {
    "Services": {
      "Policies": {
        "Services": {
          "YourServiceName": {
            "GetAll": true,
            "Delete": false
          }
        }
      }
    }
  }
}
```

- Attribute policies override config values when both are present.
