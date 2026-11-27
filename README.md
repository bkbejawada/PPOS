# Peppol Oman Participant Onboarding Portal (PPOS) · Advintek

A web application for organisations in Oman to register as Peppol participants: self-registration, a guided onboarding application, document collection, approval workflow, notifications, reporting and an immutable audit trail.

**Stack:** ASP.NET Core 8 (Razor Pages) · PostgreSQL 16 · Entity Framework Core · Bootstrap 5 · QuestPDF · ClosedXML · Microsoft Graph (SharePoint/OneDrive storage)

---

## Quick start

### Option A: Docker (recommended)

```bash
cp .env.example .env        # set passwords, base URL; DEMO_MODE=true for a demo
docker compose up -d --build
# open http://localhost:8080
```

Add ClamAV virus scanning with `docker compose --profile av up -d`, then set **Security › ClamAV host** to `clamav` in *Admin › Settings*.

### Option B: Local

Requirements: .NET 8 SDK and PostgreSQL 14+.

```bash
# adjust ConnectionStrings:Default in src/PeppolOman.Portal/appsettings.json
cd src/PeppolOman.Portal
dotnet run --no-launch-profile --urls http://localhost:8080
```

The database schema is created and seeded automatically on first start (EF Core migrations).

### Default accounts (change them before go-live)

| Role | Email | Password |
|---|---|---|
| Administrator | admin@peppol.om | Admin@12345! |
| Approver (demo) | approver@peppol.om | Demo@12345! |

Participants self-register at `/Account/Register`. Set `Seed:AdminEmail` and `Seed:AdminPassword` (or `ADMIN_EMAIL` and `ADMIN_PASSWORD` in `.env`) to seed your own admin, and `Seed:DemoUsers=false` to skip the demo approver.

**Demo mode** (`Portal:DemoMode=true`) shows the email-verification and password-reset links on screen when SMTP isn't configured yet. Turn it off in production.

---

## Branding

The portal uses the Advintek look from the Oman eInvoice Gap Analysis tool: the Advintek logo, a blue `#185EA9` to green `#9ECC46` gradient, Roboto, and white rounded cards with a white sidebar and top bar. Everything can be white-labelled in *Admin › Settings & branding* without code changes: company name, product name, tagline, primary, dark and accent colours, footer text and logo upload. These also appear on generated PDFs and in the email sign-off.

## What's included

### Participant
- Self-registration: company name, CR number, contact, email, mobile, password, CAPTCHA, terms
- Email verification, then account activation and sign-in
- Forgot and reset password, account lockout (5 attempts for 15 minutes), CAPTCHA after repeated failures
- A 7-step wizard: Legal entity › VAT › Contacts › Peppol & ERP › Readiness & scope › Documents › Review & submit
  - Save-and-resume at every step, a completion bar and step ticks, inline validation
  - Progressive disclosure (VAT fields, VAT group, go-live date, "Other" scope) and tooltips
  - Pre-filled from the registration details, with an option to copy from a previous application
  - Drag-and-drop uploads with progress bars, in-browser preview of PDFs and images, file versioning
- A dashboard with status cards, a clarification alert, a stage tracker, a timeline and messages

### Approver
- A review queue with KPIs (pending, clarification, SLA overdue, monthly approvals and rejections), search, filters and pagination
- A review screen with automated checks (all rules re-validated, duplicate Peppol ID, related applications), all data and documents, and a per-application audit trail
- Actions: **Approve** (locks the record, logs the audit entry, sends the email, generates the onboarding package PDF in the folder, and marks the application ready for provisioning), **Request clarification** (comments mandatory), and **Reject** (reason mandatory)
- An internal processing section (staff only): onboarding stage, assigned officer and approver, risk assessment, internal notes and internal comments
- "Mark provisioned & live" after SMP/Directory registration

### Administrator
- A dashboard showing total, monthly, approved, pending and rejected applications, SLA compliance, average decision time, storage use, user statistics, stages and readiness
- Users & roles: create staff or participant users, change roles, activate or deactivate, and unlock
- Master data: every dropdown (company types, sectors, governorates, ID schemes, ERP systems, readiness statuses, onboarding stages, risk levels and more)
- Required documents: name, mandatory rule (always, if VAT registered, or optional), allowed types, maximum size and multiple uploads
- Email templates with placeholders, on/off switches and extra recipient lists
- Email outbox showing every generated email and its delivery status
- Settings: storage provider, SharePoint, SMTP, SLA, approver notification list, ClamAV, and validation patterns (regex)
- Audit log with filters and a **Verify integrity** button that recomputes the hash chain

### Reports
Filter by application number, company, CR, VAT, participant ID, readiness, status, and submission or approval date ranges. Export to **Excel** or **PDF**.

---

## Business rules implemented

| # | Rule | Where |
|---|---|---|
| 1 | VAT Registered = Yes requires a VAT number and VAT certificate | Step 2 and step 6 (`WhenVatRegistered` document rule) |
| 2 | VAT group member requires a group number and name | Step 2 |
| 3 | Ready for production requires a go-live date and production environment | Step 5 |
| 4 | Readiness = Production Live requires production environment = Yes | Step 5 |
| 5 | "Other" document type requires a description | Step 5 |
| 6 | Submit only when legal entity, business contact, verified email, mandatory documents and at least one scope are complete | `ValidateForSubmitAsync` |
| 7 | Participant Registration Form must be uploaded | Document requirement `REG_FORM` (Always) |
| 8 | CR expiry date can't be in the past (with a warning within 30 days) | Step 1 |
| 9 | Target go-live date can't be before today | Step 5 |

**Additional controls (recommended additions):**
- Format checks: CR number, Oman VAT (`OM` + 10 digits), phone, email, website and postal code, all configurable by regex
- Peppol identifier validation per scheme: GLN check digit (0088), mod-11 (9908), 0210 format, and a generic format check
- Duplicate checks: one organisation per CR at registration, no duplicate scheme and identifier pair across active applications, and one open application per organisation
- An authorised signatory and declaration at submission, plus an optional Letter of Authorisation document
- A mandatory participant response when resubmitting after clarification
- Optimistic concurrency so two reviewers can't overwrite each other
- An SLA target with overdue flags and a compliance KPI
- A provisioning status (Not ready › Ready › Provisioned) for the hand-off to SMP/SML registration

---

## Architecture

```
src/PeppolOman.Portal
├── Domain/Entities.cs            Organisation, User, OnboardingApplication, Document, Comment,
│                                 StatusHistory, AuditLog, LookupValue, DocumentRequirement,
│                                 EmailTemplate, EmailMessage, SystemSetting
├── Data/AppDbContext.cs          EF Core + Npgsql (snake_case), sequence for application numbers
├── Data/Migrations               incl. AuditImmutability (DB triggers)
├── Services/
│   ├── OnboardingValidator.cs    step and submission rules
│   ├── WorkflowService.cs        state machine + DocumentService
│   ├── Storage.cs                IDocumentStorage: LocalStorage | SharePointStorage (Graph)
│   ├── FileScanner.cs            signature check + optional ClamAV
│   ├── EmailService.cs           templates + outbox + background SMTP dispatcher
│   ├── AuditService.cs           field-level change capture
│   ├── PdfService.cs             onboarding package, PDF/Excel reports
│   ├── SettingsService.cs        DB-backed config, secrets encrypted with Data Protection
│   └── Support.cs                BCrypt hasher, CAPTCHA, lookups, seeding
└── Pages/                        Account, Applications (participant), Review, Reports, Admin, Files
```

**Workflow:** `Draft → Pending Approval → (Returned for Clarification ↔ Pending Approval) → Approved | Rejected`. Transitions are enforced by `WorkflowService`, and each one writes status history, an audit entry and an email.

**Application numbers:** `POM-{year}-{000001}` from a PostgreSQL sequence, so they're safe under concurrent load.

### Security
- Native ASP.NET Core Identity (no Azure AD or Entra ID), **BCrypt** password hashing (work factor 12)
- Password policy of 10+ characters with upper, lower, digit and symbol; lockout; email confirmation required
- HttpOnly, SameSite=Strict cookies with a 30-minute sliding session; the security stamp is re-validated every 5 minutes (role changes and deactivation take effect)
- Rate limiting on authentication endpoints and a self-hosted CAPTCHA (no third-party calls)
- Role-based authorisation per folder; participants can only read their own organisation's data and files
- CSP, X-Frame-Options, nosniff, Referrer-Policy and HSTS (non-development)
- Files are served only through an authorised endpoint, never from a public path; a content-signature check runs on upload, with optional ClamAV
- Secrets (SharePoint client secret, SMTP password) are encrypted at rest
- **Immutable audit log**: PostgreSQL triggers block UPDATE, DELETE and TRUNCATE, and each record carries a SHA-256 hash chained to the previous one, which you can verify from the UI

### Document storage: SharePoint / OneDrive
Switch *Admin › Settings › Storage provider* to `SharePoint` and fill in:

1. **Entra app registration (storage only):** this is used only for server-to-server access to the document library. Portal users still sign in with native accounts.
   - Application permission: `Sites.Selected` (recommended, then grant the app write access to the one site) or `Sites.ReadWrite.All`
   - Create a client secret
2. **Settings:** tenant ID, client ID, client secret, site URL (for example `https://contoso.sharepoint.com/sites/PeppolOnboarding`), library (for example `Documents`), and root folder (`Peppol Oman Participants`)
3. **Optional metadata columns** in the library, all single line of text: `ApplicationNumber`, `CompanyName`, `SubmissionDate`, `ApplicationStatus`, `ParticipantName`
4. Click **Test SharePoint connection**

Folders are created automatically as `Peppol Oman Participants/POM-2026-000001_ABC LLC`. Files of 4 MB or less upload directly, and larger files use resumable upload sessions. Metadata is updated on upload and on every status change. SharePoint keeps file versions, and the portal also keeps its own version history.

### Email
With SMTP blank, emails are rendered and stored in the outbox as **Logged**. Configure SMTP (Office 365, SendGrid, SES and so on) in *Admin › Settings* and the background dispatcher sends them, retrying failures up to 5 times.

### Scaling to 10,000+ participants
- Stateless web tier (the Data Protection key ring sits on a shared volume), so you can run several replicas behind a load balancer
- Indexed lookups on status, CR, VAT, Peppol ID and submission date, with server-side paging everywhere
- Database-backed email outbox, so no messages are lost on restart
- Health endpoint at `/health` for load balancers and orchestrators
- For high availability, use managed PostgreSQL (Azure Database for PostgreSQL Flexible Server or similar) with zone redundancy, two or more app replicas, and shared storage for `/data/keys`

---

## Roadmap (not in this MVP)
- Arabic / RTL UI (English only by request)
- Fully dynamic form-field designer (dropdown values, documents, validation patterns, templates and stages are already configurable)
- Maker-checker for admin configuration changes
- Live CR and VAT verification APIs (MOCIIP / OTA) when available
- Automatic SMP registration and Peppol Directory publishing via the access point provider's API
- CR expiry reminders and scheduled SLA escalation emails
- Multi-factor authentication (TOTP), which Identity supports and can be enabled
- Multiple users per organisation with self-service invitations (admins can already add users to an organisation)
