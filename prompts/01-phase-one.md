# PHASE 1 — Smart Vehicle Access Control System

Act as a senior software architect and full-stack backend engineer.

Create a new independent project named `smart-vehicle-access` in the current workspace. Do not modify other existing projects.

## Objective

Build a local-first vehicle access control and monitoring platform. The first version will run on a local PC for testing and architectural validation. Later, it will be deployed as a dedicated PC Server application.

## Technology stack

- Next.js with App Router
- TypeScript strict mode
- Node.js
- SQLite
- Prisma ORM
- Zod validation
- REST API
- Tailwind CSS
- npm

Use stable, mutually compatible dependency versions.

## Core architecture

External API → Access Request → Door Controller → Door Feedback → Hikvision ANPR → Validation Engine → Database → Dashboard.

## 1. External API

Implement:

- `POST /api/v1/access/request`
- `POST /api/v1/doors/events`
- `POST /api/v1/anpr/events`
- `GET /api/v1/access/requests`
- `GET /api/v1/violations`
- `GET /api/v1/devices`
- `GET /api/v1/dashboard`
- `GET /api/v1/health`

An external access request must support:

- requestId
- licensePlate
- doorId
- command: OPEN
- timestamp
- optional externalUserId

Validate and authenticate incoming requests.

Store every valid request before processing it.

Implement idempotency to prevent duplicate door commands.

## 2. Door Controller

Create a modular DoorController adapter interface.

Support:

- OPEN command
- Door opening feedback
- Door opened feedback
- Door closed feedback
- Device offline status
- Command timeout
- Command failure

Separate command acknowledgement from actual physical door opening confirmation.

Never mark a door as physically opened based only on successful command transmission.

Provide a MockDoorController for local development.

Real hardware control must remain disabled until explicitly configured.

## 3. Hikvision ANPR integration

Create a modular ANPR adapter interface.

Support incoming events containing:

- eventId
- cameraId
- doorId
- licensePlate
- capturedAt
- confidence
- direction
- vehicleImage
- plateImage

Provide a MockANPR adapter.

Prepare the architecture for future Hikvision ISAPI integration without assuming a specific camera model or unsupported API capabilities.

## 4. Validation Engine

Correlate access requests, confirmed door opening events and ANPR events using door ID, timestamps and access session IDs.

Implement configurable access sessions.

Default access window: 60 seconds after confirmed door opening.

Default permitted vehicles per session: 1.

Normalize license plates before comparison.

Support the following statuses:

- REQUEST_RECEIVED
- COMMAND_SENT
- DOOR_OPENED
- VEHICLE_DETECTED
- ACCESS_GRANTED
- PLATE_MISMATCH
- UNAUTHORIZED_ENTRY
- MULTIPLE_VEHICLES
- PLATE_UNREADABLE
- NO_VEHICLE
- DOOR_TIMEOUT
- DEVICE_OFFLINE
- COMMAND_FAILED
- SESSION_EXPIRED

Do not automatically close a physical door in response to a violation.

Prevent duplicate camera events from creating false multiple-vehicle violations.

Handle delayed and out-of-order events.

Uncertain correlations must be flagged for manual review.

## 5. Database

Create Prisma models for:

- Users
- Doors
- Cameras
- Devices
- AccessRequests
- AccessSessions
- DoorEvents
- ANPREvents
- Violations
- VehicleImages
- AuditLogs
- SystemSettings
- ApiClients

Use proper relations, indexes, unique identifiers and UTC timestamps.

Preserve original and normalized license plates.

Store images locally using a configurable storage directory.

## 6. Security

Implement:

- API authentication
- Admin authentication
- Input validation
- Role-based authorization foundation
- Rate limiting
- Audit logging
- Secure environment configuration
- Safe file storage
- Request replay protection

Never commit credentials or API secrets.

Bind the development environment to localhost by default.

## 7. Simulation Engine

Create a local simulation API supporting:

- Correct vehicle entry
- Wrong vehicle entry
- Entry without authorization
- Multiple vehicles
- Door opening failure
- Camera offline
- Unreadable license plate
- No vehicle after door opening
- Duplicate and delayed events

Simulation must never activate real hardware.

Seed the database with realistic demonstration data.

## 8. Frontend preparation

Create only a minimal functional application shell.

Prepare reusable API types, service clients, routes and shared components.

Do not spend significant time designing the final UI. Gemini will implement the interface in Phase 2.

## 9. Future PC Server compatibility

Keep the project compatible with future Windows and Linux deployment.

Avoid hardcoded absolute paths and cloud-only dependencies.

Separate:

- Application
- Database
- Image storage
- Configuration
- Logs
- Hardware adapters

Do not implement production installers, Docker deployment or Windows services during this phase.

## 10. Handoff documentation

Create:

- README.md
- ARCHITECTURE.md
- API_CONTRACT.md
- DATABASE_SCHEMA.md
- GEMINI_HANDOFF.md
- .env.example

GEMINI_HANDOFF.md must describe implemented features, API endpoints, data types, frontend requirements, simulation controls and unfinished tasks.

## Completion requirements

Run database migrations, seed the database, execute tests, type checking and production build.

Verify that the application starts locally.

Do not claim that real Hikvision or door controller integration is complete.

Complete Phase 1 only. Do not implement Gemini's full UI scope.