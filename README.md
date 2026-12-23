# Imara Bank Kenya (IBK) — 24/7 Smart ATM Terminal (v2.0)

A modern, dark emerald & gold **24/7 Smart ATM Terminal** simulation built with **C#**, **.NET 10.0 WPF**, and **SQLite**. Redesigned in v2.0 as a sleek fintech kiosk interface implementing realistic Kenyan commercial banking rules, atomic database transactions, SHA-256 PIN security, an interactive mini-statement audit trail, and a styled in-app thermal receipt viewer.

Originally developed for **APT1030A: Fundamentals of Programming Languages** at the United States International University-Africa (USIU-Africa), and remodeled into a modular v2.0 WPF desktop application.

## What's New in v2.0

* **Live Light & Dark Themes (WPF):** Switch instantaneously between the **Dark Emerald & Gold** kiosk theme and the **Crisp Light Private-Bank** theme using the Sun/Moon toggle button on both the lock screen and authenticated header bar. Theme preference is persisted in SQLite (`AppSettings`).
* **Overview Dashboard & Virtual Debit Card:** Displays a styled virtual Imara Bank debit card, available balance with a **Hide/Show privacy toggle**, inflow/outflow/event KPI cards, and recent account activity.
* **Mini-Statement & Audit Trail Screen:** Filterable transaction history (`All Activity`, `Financial Only`, `Security & Audit`) powered by SQLite, complete with printable mini-statement slip export.
* **Styled In-App Receipt Viewer:** Replaces plain popups with a realistic monospace thermal receipt modal featuring **Copy Receipt** and **Open Folder** actions while still archiving timestamped `.txt` slips in `Receipts/`.
* **Atomic SQLite Transactions & PIN Hygiene:** Deposits, withdrawals, and inter-account transfers run inside atomic SQLite transactions, and PIN changes verify credentials directly without polluting the login audit log.
* **Clean Modular Architecture:** Organized into `Models/`, `Data/`, `Services/`, `Themes/`, and `Views/`. Runtime database files (`imara_atm.db`) and generated receipts are excluded from version control.

## Core Features

* **Dual Data Persistence:** Relational SQLite database (`imara_atm.db`) created automatically on launch, plus timestamped `.txt` receipts generated via `System.IO`.
* **Cryptographic Security:** 4-digit customer PINs are salted and hashed with `SHA256.HashData()`. Plain-text PINs are never stored.
* **Kenyan Banking Business Rules:** Enforces ATM withdrawal limits (**Minimum KES 200**, **Maximum KES 40,000**) strictly in **multiples of KES 100**, with real-time eligibility previews as you type.
* **Forensic Audit Trail:** Append-only SQLite `Transactions` table permanently logs logins, failed attempts, lockouts, card ejections, inactivity timeouts, PIN updates, declined requests, and all financial movements.
* **Real-Time Funds Transfer:** Dynamically validates recipient Imara Bank account numbers as you type and prevents self-transfers or overdrafts.
* **Session Security:** 3-strike PIN lockout and a 60-second global inactivity auto-lock countdown badge powered by WPF `InputManager.PreProcessInput`.

## Technology Stack

* **Language:** C#
* **Framework:** Microsoft .NET 10.0 SDK (`net10.0-windows`)
* **GUI:** WPF (Windows Presentation Foundation)
* **Database:** SQLite (`Microsoft.Data.Sqlite`)

## Installation & Setup

1. **Prerequisites:** Install the [.NET 10.0 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) on Windows.
2. **Clone the Repository:**
   ```powershell
   git clone https://github.com/BlairByteWorks/ImaraBankATM.git
   cd ImaraBankATM
   ```
3. **Build the Application:**
   ```powershell
   dotnet build
   ```
4. **Run the ATM:**
   ```powershell
   dotnet run
   ```

## Demo Accounts

On first launch, when `imara_atm.db` is empty or does not yet exist, the application automatically seeds three Kenyan demo accounts:

| Account Name | Account Number | 4-Digit PIN | Opening Balance |
| :--- | :--- | :--- | :--- |
| Wanjiku Kamau | `011094827100` | `1234` | KES 65,400.00 |
| Otieno Omondi | `011094827101` | `2580` | KES 28,500.00 |
| Amina Hassan | `011094827102` | `4321` | KES 142,000.00 |

## Project Structure

```text
ImaraBankATM/
├── Assets/
│   └── background.jpg          # Custom architectural background for the lock screen
├── Data/
│   └── DatabaseManager.cs      # SQLite schema, seeding, atomic transactions, & queries
├── Models/
│   ├── AccountStats.cs         # Aggregated inflow, outflow, and event KPI model
│   ├── BankAccount.cs          # Account model with card masking & initials helpers
│   ├── OperationResult.cs      # Typed result wrapper for ATM actions
│   ├── ReceiptData.cs          # Receipt slip payload model
│   └── TransactionRecord.cs    # Audit trail record with badge & signed amount helpers
├── Services/
│   ├── ReceiptService.cs       # Thermal-style .txt receipt & mini-statement generator
│   └── ThemeManager.cs         # Live Dark / Light theme switching & persistence
├── Themes/
│   ├── DarkColors.xaml         # Dark Emerald & Gold palette dictionary
│   ├── LightColors.xaml        # Crisp Light Private-Bank palette dictionary
│   └── ImaraStyles.xaml        # Shared DynamicResource styles & control templates
├── Views/
│   ├── ReceiptDialog.xaml      # Styled in-app thermal receipt modal
│   └── ReceiptDialog.xaml.cs
├── App.xaml / App.xaml.cs      # Application entry point & database initialization
├── MainWindow.xaml / .cs       # Kiosk lock screen, dashboard, & 6 ATM service views
└── ImaraBankATM.csproj         # .NET 10 WPF project configuration
```

*Note: `imara_atm.db` and `Receipts/` are generated at runtime inside the application output directory and ignored by `.gitignore`.*
