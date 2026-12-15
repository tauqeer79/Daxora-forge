# Single sign-on with Entra ID or Okta

Daxora ETL signs people in with OpenID Connect, sets their role from their groups, and can let the identity provider
create, update and deactivate accounts automatically (SCIM 2.0). Local accounts keep working alongside; keep at least
one local administrator as a break-glass account.

## 1. Sign-in (OpenID Connect)

Register Daxora ETL as a web application in the identity provider:

| Setting | Value |
|---|---|
| Redirect (callback) URL | `https://<your Daxora ETL address>/auth/sso/callback` |
| Grant | Authorization code (PKCE is always used) |
| Scopes | `openid profile email` (Okta: add `groups` if groups should come from userinfo) |

Then in `appsettings.json` (keep the secret in an environment variable, `Authentication__Oidc__ClientSecret`):

```json
"Authentication": {
  "Oidc": {
    "Enabled": true,
    "DisplayName": "Contoso sign-in",
    "Authority": "https://login.microsoftonline.com/<tenant-id>/v2.0",
    "ClientId": "<application (client) id>",
    "UserNameClaim": "preferred_username",
    "DefaultRole": "Viewer",
    "AutoCreateUsers": true
  }
}
```

Okta: `"Authority": "https://<your-org>.okta.com"` (or your custom authorization server, e.g. `https://<your-org>.okta.com/oauth2/default`).

## 2. Roles from groups

On **Admin › Users & Roles › Single sign-on**, map groups (or app roles) to Daxora ETL roles. At every sign-in the
person gets the highest mapped role among their groups. People in no mapped group keep their current role, and new
accounts get `DefaultRole`. Tick *Only people in a mapped group may sign in* to refuse everyone else.

Where the groups come from:

* **Entra ID**: in the app registration, *Token configuration › Add groups claim* (security groups). Entra sends group
  **object IDs**, so map the IDs, or choose *sAMAccountName* / cloud group names where your directory supports it.
  App roles (*App roles* in the registration, assigned to users or groups) arrive in the `roles` claim and are read too:
  you can create app roles named `Administrator`, `DataEngineer`, `Operator`, `Viewer` and map them one to one.
  People in more than 200 groups get a pointer instead of a list (the "groups overage"); Daxora ETL then asks Microsoft
  Graph for their groups with the sign-in's token. For that, add the delegated permission **GroupMember.Read.All** (with
  admin consent) and put it in the scopes: `"Scopes": "openid profile email GroupMember.Read.All"`. National clouds:
  set `"GraphUrl"`.
* **Okta**: add a *groups* claim to the ID token (filter, for example, *Starts with* `Daxora ETL-`), or request the
  `groups` scope. Okta sends group names.

If the claim has another name, set *Groups claim* on the same page. The last active administrator is never demoted by a
group change; the sign-in audit records it instead.

## 3. Automatic provisioning (SCIM 2.0)

On the same page, **Create SCIM token** and copy it (it is shown once; Daxora ETL keeps only a hash). The SCIM address is
`https://<your Daxora ETL address>/scim/v2`.

* **Entra ID**: *Enterprise applications › your app › Provisioning › Automatic*. Tenant URL = the SCIM address, Secret
  token = the token. Scope *Sync only assigned users and groups*. Under *Mappings*, keep **Provision Microsoft Entra ID
  Users** and turn **groups provisioning off** (Daxora ETL maps groups to roles instead). To set roles through
  provisioning, map `AppRoleAssignmentsComplex([appRoleAssignments])` to `roles`.
* **Okta**: *Applications › your app › General › App settings › Enable SCIM provisioning*. SCIM connector base URL = the
  SCIM address, unique identifier field = `userName`, supported actions: *Push New Users*, *Push Profile Updates*,
  authentication mode *HTTP Header* with the token. Do not enable *Push Groups*.

What provisioning does:

| Identity provider action | Daxora ETL |
|---|---|
| Assign a person | Creates the account (signs in through SSO only, no password); role from `roles` or the mappings, otherwise Viewer |
| Change name, e-mail, user name | Updates the account |
| Unassign, deactivate or delete | Disables the account and ends its sessions; runs, audit and ownership keep their history |
| Reassign or reactivate | Enables the account again |

Every change is in the audit log as `scim.create`, `scim.patch`, `scim.replace` or `scim.delete`. Provisioning never
disables or demotes the last active administrator. **Revoke token** stops provisioning at once.

## 4. SAML 2.0 instead of OpenID Connect

For identity providers or policies that require SAML, configure `Authentication:Saml` (both can be on; the sign-in page
shows a button for each):

```json
"Authentication": {
  "Saml": {
    "Enabled": true,
    "DisplayName": "Contoso sign-in (SAML)",
    "IdpEntityId": "https://sts.windows.net/<tenant-id>/",
    "IdpSsoUrl": "https://login.microsoftonline.com/<tenant-id>/saml2",
    "IdpCertificate": "<the identity provider's signing certificate, base64 or PEM>",
    "DefaultRole": "Viewer",
    "AutoCreateUsers": true
  }
}
```

In the identity provider, create a SAML application with:

| Setting | Value |
|---|---|
| Entity ID / Audience | `https://<your Daxora ETL address>/auth/saml` (or `SpEntityId` if you set one) |
| Reply / ACS URL | `https://<your Daxora ETL address>/auth/saml/acs` (HTTP-POST) |
| Name ID | the e-mail or user principal name (Daxora ETL's user name) |
| Signing | sign the assertion or the response, SHA-256; do not encrypt the assertion |
| Group claim | Entra ID: *Add a group claim*; Okta: a group attribute statement named `groups` |

Daxora ETL's metadata is at `/auth/saml/metadata`. Group mappings on the Users page apply to SAML sign-ins too. During a
certificate rollover, put both certificates in `IdpCertificate`, separated by a semicolon. Sign-ins started at the
identity provider (without coming from Daxora ETL first) are refused; each response is accepted once.
