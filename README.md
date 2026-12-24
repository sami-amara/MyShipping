# MyShipping

**A full-stack shipping management platform built with ASP.NET Core 9: customers create and pay for shipments, and staff move them through a role-based approval workflow.**

![.NET 9](https://img.shields.io/badge/.NET-9.0-512BD4)
![ASP.NET Core MVC](https://img.shields.io/badge/ASP.NET%20Core-MVC%20%2B%20Web%20API-512BD4)
![SQL Server](https://img.shields.io/badge/SQL%20Server-EF%20Core%209-CC2927)
![Payments](https://img.shields.io/badge/Payments-Stripe%20%7C%20PayPal-635BFF)

I built this project to learn, end to end, how a real business application is designed: authentication, payments, background rules, auditing and an admin panel. Everything in this README is implemented in the code.

---

## Screenshots

| Admin dashboard | Shipments list |
|---|---|
| ![Dashboard](docs/screenshots/dashboard.png) | ![Shipments](docs/screenshots/shipments-list.png) |

| Shipment details and activity history | Refund page |
|---|---|
| ![Shipment details](docs/screenshots/shipment-details.png) | ![Refund](docs/screenshots/refund.png) |

---

## What it does

**For customers**
- Register, confirm the email address, sign in and manage the profile.
- Create a shipment: sender and receiver, package, shipping type and a calculated shipping rate.
- Pay with **Stripe** or **PayPal** and follow the shipment status.

**For staff (admin panel)**
- A dashboard with monthly shipments and revenue, a 30-day trend, shipments by status and top destination cities.
- A shipment workflow where every step is limited to the right role (see below).
- Payment transactions with filters, details and full refunds.
- User management, deactivated accounts, audit logs, an audit timeline and a security audit log.
- Lookup tables (countries, cities, shipping types, subscription packages) with server-side search and paging.
- Live status updates in the shipments list through SignalR.

The interface supports **Arabic and English** (resource-based localization).

---

## Shipment lifecycle

A shipment can only move along these steps. The rules are enforced **on the server**, not only in the interface.

```mermaid
stateDiagram-v2
    [*] --> Created
    Created --> Updated: customer edits
    Created --> Approved: Reviewer or Admin
    Updated --> Approved
    Approved --> ReadyForShipping: Operation (carrier assigned)
    ReadyForShipping --> Shipped: Operation Manager
    Shipped --> Delivered: Operation Manager
    Shipped --> Returned: Operation Manager
    Created --> Cancelled: Admin
    Updated --> Cancelled: Admin
    Approved --> Cancelled: Admin
    ReadyForShipping --> Cancelled: Admin
    Created --> Deleted: Admin (soft delete)
    Approved --> Refunded: Admin (paid)
    Returned --> Refunded: Admin (paid)
```

A paid shipment can be refunded while it is `Created`, `Updated`, `Approved`, `ReadyForShipping` or `Returned`. A shipment that is already `Shipped` must be returned first.

### Roles

| Action | Roles allowed |
|---|---|
| Approve | Admin, Reviewer |
| Mark ready (assign carrier) | Admin, Operation |
| Ship, deliver, return | Admin, Operation Manager |
| Cancel, refund, delete | Admin |
| Users, audit logs, security audit | Admin |
| Dashboard, shipments, payments, lookup tables (view) | Admin, Reviewer, Operation, Operation Manager |

---

## Architecture

The solution is split into layers, and both web applications share the same business and data layers.

```mermaid
graph TD
    Browser[Browser]
    UI[UI: ASP.NET Core MVC + Razor<br/>pages, admin area, localization]
    API[WebApi: REST + SignalR hub<br/>JWT bearer + refresh-token cookie]
    BLL[Business: services, rules, validation, payment gateways]
    DAL[DataAccessLayer: EF Core 9, repositories, migrations]
    DB[(SQL Server)]
    Pay[Stripe / PayPal]

    Browser -->|pages| UI
    Browser -->|workflow and payment actions, live updates| API
    UI --> BLL
    API --> BLL
    BLL --> DAL
    DAL --> DB
    BLL -->|payments, refunds| Pay
    Pay -->|webhooks| API
```

| Project | Purpose |
|---|---|
| `UI/` | MVC application: customer pages and the admin area (Razor views, localization, security headers). |
| `WebApi/` | REST API, authentication (JWT + refresh tokens), payment webhooks and the SignalR notification hub. |
| `Business/` | Services, shipment and payment rules, DTOs, logging and the payment gateway abstraction. |
| `DataAccessLayer/` | `DbContext`, repositories, EF Core migrations and seed data. |
| `Domains/` | Database entities. |
| `AppResource/` | Resource files for Arabic and English texts. |
| `WebApi.Tests/` | xUnit tests. |

---

## Security and reliability

- **Authentication:** ASP.NET Identity with email confirmation. Short-lived JWT access tokens plus a refresh-token cookie.
- **Refresh tokens:** stored as hashes (SHA-256), rotated on use, with a short grace window for parallel requests and detection of token reuse.
- **Authorization:** role checks on every admin controller and every API endpoint.
- **Payments:** Stripe and PayPal webhooks are verified, and webhook processing is idempotent so a repeated event is not applied twice. Refunds go through the same gateway abstraction (`IPaymentGateway`).
- **Business rules on the server:** for example, a shipped or delivered shipment cannot be refunded before it is returned, and only an Admin can cancel.
- **Web protections:** anti-forgery tokens on state-changing MVC actions (deletes are POST requests), HTML encoding in the admin views, security headers including a Content Security Policy, HTTPS redirection and HSTS, and rate limiting.
- **Auditing:** account audit log, security audit log with event types, and a shipment audit timeline. Requests carry a correlation id that appears in the logs.
- **Logging:** Serilog (file and SQL Server sinks). Unhandled errors return a generic message to the client. Details are written to the logs only.
- **Secrets:** nothing sensitive is committed. Use User Secrets or environment variables (see below).

---

## Tech stack

| Area | Technology |
|---|---|
| Framework | ASP.NET Core 9 (MVC and Web API), C# |
| Data | SQL Server, Entity Framework Core 9 (code-first migrations) |
| Auth | ASP.NET Identity, JWT bearer, refresh-token cookie |
| Real time | SignalR |
| Payments | Stripe, PayPal (sandbox/test mode) |
| Email | SendGrid |
| Logging | Serilog |
| Mapping | AutoMapper |
| API docs | Swagger (development only) |
| Front end | Razor views, Bootstrap 5, Purple Admin template, Chart.js |
| Tests | xUnit, Moq |

The admin panel is built on the free **Purple Admin** Bootstrap template. Page layouts, workflow screens and all server-side logic were written for this project.

---

## Getting started

### Prerequisites
- .NET 9 SDK
- SQL Server (LocalDB, Express or a full instance)
- Optional: Stripe (test mode), PayPal (sandbox) and SendGrid accounts for payments and email

### 1. Clone and build
```bash
git clone https://github.com/sami-amara/MyShipping.git
cd MyShipping
dotnet build MyShipping.sln
```

### 2. Configure secrets
No credentials are stored in the repository. Set them with [User Secrets](https://learn.microsoft.com/aspnet/core/security/app-secrets) (development) or environment variables (use `__` instead of `:`, for example `PaymentGateways__Stripe__SecretKey`).

Run these for both the `UI` and `WebApi` projects (replace `<project>` with `UI` or `WebApi`):

```bash
dotnet user-secrets set "ConnectionStrings:ShippingConnection" "Server=localhost;Database=Shipping;Trusted_Connection=True;TrustServerCertificate=True" --project <project>
dotnet user-secrets set "JwtSettings:SecretKey" "<random string, 32+ characters>" --project <project>
dotnet user-secrets set "SendGrid:ApiKey" "<your key>" --project <project>
dotnet user-secrets set "PaymentGateways:Stripe:PublishableKey" "<pk_test_...>" --project <project>
dotnet user-secrets set "PaymentGateways:Stripe:SecretKey" "<sk_test_...>" --project <project>
dotnet user-secrets set "PaymentGateways:Stripe:WebhookSecret" "<whsec_...>" --project <project>
dotnet user-secrets set "PaymentGateways:PayPal:ClientId" "<sandbox client id>" --project <project>
dotnet user-secrets set "PaymentGateways:PayPal:ClientSecret" "<sandbox secret>" --project <project>
dotnet user-secrets set "PaymentGateways:PayPal:WebhookId" "<webhook id>" --project <project>
```

> The connection string above uses Windows Authentication (no password) and `TrustServerCertificate=True`. That is intended for **local development only**. For a remote or production server, remove it and use a trusted certificate.

> `UI` and `WebApi` must use the **same** `JwtSettings:SecretKey`.

### 3. Run
`UI` applies all database migrations at startup (`Database.MigrateAsync()`) and creates the `Shipping` database if needed. **Start `UI` first**, then `WebApi`.

| Project | Default URL | Points to |
|---|---|---|
| `UI` | https://localhost:7065 | `ApiSettings:BaseUrl` → WebApi |
| `WebApi` | https://localhost:7228 | `ClientApp:BaseUrl` → UI |

### 4. First admin account
On first start `UI` creates the roles (`User`, `Admin`, `Reviewer`, `Operation`, `OperationManager`).
To create the first admin, set these secrets **before** the first run. The password must meet the Identity rules: 8+ characters, upper case, lower case, digit and symbol.
```bash
dotnet user-secrets set "SeedAdmin:Email" "<admin email>" --project UI
dotnet user-secrets set "SeedAdmin:Password" "<strong password>" --project UI
```
Sign in with it, then create other users and change roles from the Users page.

### 5. Run the tests
```bash
dotnet test WebApi.Tests
```

---

## Testing

The `WebApi.Tests` project has **9 xUnit tests** for the payment webhook flow: invalid signatures, duplicate events and reconciling a transaction to Completed. Broader test coverage (shipment workflow rules and the authentication flow) is the next planned step.

## Roadmap

- More automated tests for the shipment workflow and authentication.
- A CI pipeline (build and test on every push).
- Store timestamps consistently in UTC.
- Tighten the Content Security Policy (remove inline scripts).
- Docker setup for one-command local start.

---

## About the author

I'm **Sami Amara**, an ASP.NET Core developer who learned programming through self-study and hands-on projects. I'm looking for a junior backend or full-stack .NET role.

- [Portfolio](https://github.com/sami-amara/Portfolio)
- [CV](https://github.com/sami-amara/CV-SamiAmara)
- [LinkedIn](https://www.linkedin.com/in/sami-amara-032b70416/)
