# LifeDeck

A modular, local-first personal productivity Progressive Web App built with .NET 10 and Blazor WebAssembly.

LifeDeck brings everyday productivity tools into a single workspace, including a diving logbook, task manager, notebook, calendar, personal finance tracker, blog, weather information, currency converter, and calculator.

The project demonstrates modern C# development, component-based frontend architecture, browser-based persistence, REST API integration, offline functionality, automated testing, containerization, and production deployment.

## Features

| Module | Capabilities |
| --- | --- |
| Dashboard | Overview and live record counts |
| Diving Logbook | Dive records, dive sites, depth, duration, equipment, buddy, and notes |
| Todo | Task creation, editing, deletion, and completion tracking |
| Notebook | Create, edit, delete, and search personal notes |
| Calendar | Monthly calendar and appointment management |
| Weather | Location search and current weather conditions |
| Currency Converter | Conversion between TRY, USD, EUR, GBP, CHF, JPY, CAD, and AUD |
| Calculator | Expression parsing, arithmetic operations, and parentheses |
| Personal Account | Income, expenses, categories, payment methods, and currency-specific balances |
| Blog | Local posts, tags, search, editing, and deletion |
| Data Backup | JSON backup and restore, TXT export, and XLSX export |
| Appearance | Light and dark themes |

## Technology Stack

| Area | Technologies |
| --- | --- |
| Framework | .NET 10, Blazor WebAssembly |
| Languages | C#, Razor, JavaScript, HTML, CSS |
| Architecture | Component-based UI, models, services, dependency injection |
| Data Persistence | Browser localStorage, JavaScript interop |
| External APIs | Open-Meteo, Frankfurter |
| PWA | Web App Manifest, Service Worker, Cache API |
| Data Portability | JSON, TXT, XLSX, Office Open XML |
| Testing | xUnit, Microsoft Playwright, Coverlet |
| Dependency Management | NuGet, locked package restoration |
| Containerization | Docker, Docker Compose |
| Web Server | Caddy |
| CI/CD | GitHub Actions, GitHub Container Registry |
| Security | NuGet Audit, Trivy, image provenance attestations |
| Production Environment | Ubuntu Linux, Tailscale HTTPS |
| Deployment Automation | Shell scripts, systemd, health monitoring, rollback |

## Architecture

LifeDeck is a standalone client-side application without a backend database or application server.

```text
Browser / Installed PWA
        |
Blazor WebAssembly UI
        |
Application Services
        |
        +-- Browser localStorage
        +-- JavaScript Interop
        +-- Backup and Export Services
        +-- External REST APIs
```

User-created records remain in browser storage. Weather and currency information are retrieved from external APIs.

The production application is served as static assets through Caddy inside a Docker container.

## Getting Started

### Requirements

- .NET 10 SDK version 10.0.404, as specified in global.json
- A modern web browser
- Git
- Docker and Docker Compose for container-based execution
- PowerShell 7 for optional verification scripts

### Clone the Repository

```bash
git clone https://github.com/hakanberat/LifeDeck.git
cd LifeDeck
```

### Restore Dependencies

```bash
dotnet restore LifeDeck.slnx --locked-mode
```

### Run Locally

```bash
dotnet run --project LifeDeck.csproj
```

Open the URL displayed in the terminal.

For development with automatic reload:

```bash
dotnet watch --project LifeDeck.csproj run
```

### Release Build

```bash
dotnet publish LifeDeck.csproj -c Release -o ../LifeDeck-Publish
```

The published static application is available in:

```text
../LifeDeck-Publish/wwwroot
```

Serve this directory using a static web server to verify the published application.

## Running with Docker

Start Docker Engine or Docker Desktop before running the following commands.

### Build and Start

From the repository root:

```bash
docker compose up -d --build
```

Open:

```text
http://localhost:18080
```

The address is available while the local Docker container is running.

### Check Container Status

```bash
docker compose ps
```

### View Container Logs

```bash
docker compose logs app
```

### Application Health Check

```bash
curl http://localhost:18080/healthz
```

### Stop the Container

```bash
docker compose down
```

Application records are stored in the browser rather than inside the Docker container. Stopping or replacing the container does not directly delete browser records.

## Progressive Web App

LifeDeck includes:

- Installable application manifest and icons
- Service Worker registration
- Production asset pre-caching
- Offline access to cached application assets
- Standalone application mode
- Persistent local data
- Published application update handling

Production PWA behavior should be verified using a published Release build.

Weather and currency conversion require network access to retrieve fresh API responses.

Offline availability depends on successful Service Worker installation and caching.

## Data Backup and Restore

| Format | Export | Restore | Description |
| --- | --- | --- | --- |
| JSON | Yes | Yes | Versioned backup containing all six data-management modules |
| TXT | Yes | No | Human-readable records organized by module |
| XLSX | Yes | No | Structured Excel workbook with six worksheets |

Excel files are generated using native .NET XML and ZIP APIs without a third-party Excel package.

The JSON restore process validates backup structure, previews record counts, and requires confirmation before replacing existing records.

Restoration replaces existing records rather than merging them.

The storage writer attempts to roll back changes if an error occurs. Browser storage operations are not equivalent to database transactions.

## Automated Testing

The project includes automated verification for application functionality, browser behavior, data persistence, backup operations, offline functionality, and production container behavior.

### Test Infrastructure

- xUnit unit and integration tests
- Microsoft Playwright browser tests
- Chromium, Firefox, and WebKit coverage
- Coverlet code coverage
- Data validation and persistence tests
- Backup and restore tests
- Concurrency tests
- PWA offline and update verification
- Production container browser tests
- HTTP security header verification
- Container health checks

### Build the Solution

```bash
dotnet restore LifeDeck.slnx --locked-mode
dotnet build LifeDeck.slnx -c Release --no-restore
```

### Run Unit and Integration Tests

```bash
dotnet test LifeDeck.Tests/LifeDeck.Tests.csproj -c Release --no-build --filter "Category!=Browser"
```

### Install Playwright Browsers

```powershell
pwsh LifeDeck.Tests/bin/Release/net10.0/playwright.ps1 install chromium firefox webkit
```

### Run Local Verification

```powershell
pwsh -File scripts/verify.ps1
```

### Run Verification with Browser Tests

```powershell
pwsh -File scripts/verify.ps1 -Browser chromium
```

The verification script performs locked dependency restoration, NuGet auditing, Release compilation, unit and integration testing, coverage collection, publication, and optional browser testing.

Verification results are stored locally under TestResults/Runs.

### Validated Test Results

| Test Suite | Successful Executions |
| --- | ---: |
| Unit and Integration | 43 |
| Cross-Browser Tests | 21 |
| Production Container Browser Tests | 7 |
| Total | 71 |

These figures represent the successfully validated CI pipeline and may change as the test suite evolves.

## Continuous Integration and Image Publication

The GitHub Actions workflow automates the following stages:

### Validation

- Locked NuGet dependency restoration
- Dependency vulnerability auditing
- Release compilation
- Unit and integration tests
- Code coverage collection
- Published artifact verification

### Browser Testing

- Chromium
- Firefox
- WebKit
- Application functionality
- Browser persistence
- Offline behavior and application updates

### Container Verification

- Docker image construction
- Trivy vulnerability scanning
- Container health verification
- HTTP security header verification
- Asset caching and compression verification
- Production container browser testing

### Image Publication

- Publication to GitHub Container Registry
- Commit-specific image identification
- Container image provenance attestation
- Image attestation verification

Workflow results are available under [GitHub Actions](https://github.com/hakanberat/LifeDeck/actions).

## Container Registry

Verified container images are published to GitHub Container Registry.

```text
ghcr.io/hakanberat/lifedeck:main
```

The publication workflow includes image provenance verification and security scanning.

## Production Infrastructure

LifeDeck has been deployed on a private Ubuntu Linux server.

```text
GitHub Repository
        |
GitHub Actions
        |
Automated Tests
        |
Docker Build and Security Scan
        |
GitHub Container Registry
        |
Manual Production Deployment
        |
Ubuntu Server / Docker / Caddy
        |
Tailscale HTTPS
        |
Browser / Installed PWA
```

### Production Environment

- Ubuntu Linux
- Docker Engine
- Caddy static web server
- Private Tailscale network
- HTTPS access
- Container health checks
- Automatic container restart policy
- Loopback-bound application port

### Deployment Automation

The repository includes optional production deployment automation:

- Docker Compose production configuration
- GitHub Container Registry image retrieval
- Successful CI run verification
- Image provenance verification
- Trivy security scanning
- Health-based deployment verification
- Previous-image rollback
- Systemd services and timers
- Automated health monitoring

Automated CI and container image publication are active.

The current production server uses manual deployment. Server-side continuous deployment and automatic rollback scripts are included in the repository but are not enabled on the current production server.

## Security

The application and its container infrastructure include:

- Non-root container execution
- Read-only container filesystem
- Dropped Linux capabilities
- No-new-privileges configuration
- Temporary writable filesystem mounts
- Content Security Policy
- HTTP security headers
- Container health checks
- Locked NuGet dependencies
- Dependency vulnerability auditing
- Trivy container vulnerability scanning
- Container image provenance verification
- Private HTTPS access through Tailscale

HIGH container vulnerabilities are reported, while CRITICAL vulnerabilities block image publication under the current CI policy.

## Project Structure

```text
LifeDeck/
|-- .github/
|   `-- workflows/            # GitHub Actions CI pipeline
|-- Components/               # Reusable UI components
|-- Layout/                   # Application shell and navigation
|-- LifeDeck.Tests/           # Automated test suite
|-- Models/                   # Application and data models
|-- Pages/                    # Application modules
|-- Properties/               # Development configuration
|-- Services/
|   |-- Api/                  # External API services
|   |-- Backup/               # Data export and restore
|   |-- Calculator/           # Expression parsing
|   `-- Storage/              # Browser storage abstraction
|-- deploy/                   # Production deployment automation
|-- scripts/                  # Build and verification scripts
|-- wwwroot/
|   |-- css/                  # Shared application styles
|   |-- icons/                # PWA icons
|   |-- js/                   # Browser interop
|   |-- manifest.webmanifest
|   |-- service-worker.js
|   `-- service-worker.published.js
|-- App.razor
|-- Program.cs
|-- Caddyfile
|-- Dockerfile
|-- docker-entrypoint.sh
|-- compose.yaml
|-- global.json
|-- LifeDeck.csproj
|-- LifeDeck.slnx
`-- README.md
```

## Data Privacy and Limitations

- No backend database, authentication system, or cloud synchronization.
- User-created records are stored in browser localStorage.
- Records are isolated by browser origin and browser profile.
- Data is not automatically synchronized across devices.
- Clearing browser site data may permanently remove stored records.
- JSON backups should be exported regularly.
- Backup files may contain personal and financial information.
- Currency balances are calculated from manually entered transactions.
- Currency conversion uses reference exchange rates.
- Different currency balances are not combined into a single balance.
- Blog posts are stored locally and are not published to the internet.
- External weather and currency APIs require network connectivity.

## Project Purpose

LifeDeck is a software engineering portfolio project demonstrating practical experience in:

- C# and .NET development
- Blazor WebAssembly
- Component-based frontend architecture
- Progressive Web Application development
- Local-first application design
- Browser data persistence
- REST API integration
- Data portability
- Automated software testing
- Cross-browser compatibility
- Docker containerization
- Linux production deployment
- CI/CD infrastructure
- Dependency and container security
- Application health monitoring and deployment recovery

## Author

[Hakan Berat Demircan](https://github.com/hakanberat)

**Project started:** 2026
