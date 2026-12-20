# Updated Priority — Complete Application Skeleton and UI/UX

Change the current development priority.

Our immediate objective is to build a complete, professional application skeleton and finalize the entire UI/UX before implementing the production business logic and real hardware integrations.

Preserve the existing Backend, database schema and source files.

## 1. Complete application structure

Prepare fully designed pages for:

- Dashboard
- Live Monitoring
- Access Requests
- Vehicle History
- Violations
- Doors and Barriers
- Hikvision Cameras
- Device Management
- User Management
- Roles and Permissions
- API Integration
- Notifications
- Reports
- Audit Logs
- Simulation Center
- System Settings
- Backup and Restore
- System Updates
- System Information

Every page must have a complete visual layout, including tables, filters, forms, dialogs, navigation and appropriate empty states.

## 2. User Management

Design a complete user administration interface:

- Create, edit and deactivate users
- User profiles
- User avatars
- Password management
- Password reset
- Account status
- Login history
- Active sessions
- Two-factor authentication settings
- User activity history

Prepare the following roles:

- Super Administrator
- Administrator
- Security Operator
- Observer

Create a granular permissions management interface with configurable permissions for each module.

## 3. System Settings

Create a comprehensive settings center divided into sections:

### General Settings
- System name
- Company name
- Company logo
- Language
- Time zone
- Date and time format
- Dark and light themes

### Server Settings
- Server IP address
- HTTP and HTTPS ports
- Local network access
- Domain configuration
- SSL certificate configuration
- Server status
- Automatic startup
- Application storage paths

### Database Settings
- Database type
- Database location
- Database connection status
- Storage usage
- Automatic backups
- Backup retention
- Backup and restore interface

### Security Settings
- Password policies
- Session timeout
- Login attempt limits
- Two-factor authentication
- IP access restrictions
- API authentication
- Audit logging

### Door Controller Settings
- Controller name
- IP address
- Port
- Connection protocol
- Door opening timeout
- Door feedback configuration
- Connection test interface

### Hikvision Settings
- Camera name
- IP address
- Port
- Username
- Password
- ISAPI configuration
- ANPR configuration
- Camera direction
- Assigned door
- Image storage settings
- Connection test interface

### Access Control Settings
- Authorization validity period
- Maximum vehicles per opening
- License plate comparison rules
- Duplicate event handling
- Unauthorized entry rules
- Violation severity configuration

### Notification Settings
- In-app notifications
- Email notifications
- Sound alerts
- Violation alerts
- Device offline alerts
- Notification recipients

### System Maintenance
- Application version
- Update availability
- Update history
- System logs
- Database maintenance
- Storage cleanup
- Diagnostic tools

## 4. First-Time Setup Wizard

Design a complete first-launch setup wizard for future installation on a dedicated PC Server.

Include the following steps:

1. Welcome and language selection
2. System requirements
3. Server configuration
4. Database configuration
5. Storage configuration
6. Super Administrator account creation
7. Network configuration
8. Initial device configuration
9. Configuration review
10. Setup completion

The setup wizard must be visually complete but must not modify operating system settings or activate real devices during this phase.

## 5. Login and account interface

Prepare:

- Login page
- Forgot password page
- Password reset page
- Two-factor authentication page
- Account settings
- Session expired page
- Access denied page
- System maintenance page
- System unavailable page

## 6. PC Server administration interface

Prepare a dedicated system monitoring page showing:

- CPU usage
- RAM usage
- Disk usage
- Database size
- Image storage usage
- Server uptime
- Network status
- Application services
- Connected devices
- Application version
- Last backup

Use clearly identified demonstration data until actual system monitoring is implemented.

## 7. Design requirements

- Professional enterprise security software appearance
- Desktop-first responsive design
- Dark and light themes
- Armenian, Russian and English languages
- Russian as the default language
- Collapsible sidebar
- Global search
- Notification center
- User profile menu
- Consistent icons and status indicators
- Reusable UI components
- No unnecessary visual effects

## 8. Development boundaries

At this stage, focus on the complete application design, navigation and interface structure.

Use realistic, clearly labeled mock data where necessary.

Make interface interactions functional at the demonstration level.

Do not implement production hardware integrations, operating system services, installation packages or complex production business logic yet.

Do not pretend that simulated functionality is connected to real hardware.

Do not remove existing Backend functionality.

Separate mock services from production services so that we can connect the real Backend module by module after approving the design.

## 9. Final requirements

- All pages must be accessible through navigation.
- No broken routes.
- No TypeScript errors.
- No unfinished visual layouts.
- Run the application locally.
- Verify the production build.
- Create UI_STRUCTURE.md describing all pages and components.
- Create IMPLEMENTATION_ROADMAP.md describing which modules require real Backend implementation.
- Provide the local application URL.

Do not deploy or push to GitHub.

The immediate goal is to review and approve the complete application skeleton and visual design before implementing the remaining production code.