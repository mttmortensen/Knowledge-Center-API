# Knowledge Center API

The Knowledge Center API is a custom-built ASP.NET Core Web API for capturing, organizing, and retrieving knowledge across domains, nodes, logs, and tags. Inspired by GitHub's green contribution squares, it supports daily progress tracking via `LogEntries` and links all knowledge together in a structured, queryable system.

## 🚀 Features

- **Passkey Auth**: Passwordless sign-in with passkeys and a cookie session
- **Log Entries**: Create, retrieve, tag, and analyze personal knowledge logs
- **Tags**: Categorize logs with customizable tags
- **Knowledge Nodes**: Link logs to specific knowledge categories
- **Domains**: Group related knowledge nodes under shared umbrellas
- **Demo Mode**: Read-only access for frontend testing and previews
- **Rate Limiting**: Basic client-side spam protection
- **Future Ready**: Planned `/search` and `/stats` endpoints to expand analytic insights

## 📦 Tech Stack

- **Language**: C#
- **Framework**: ASP.NET Core 9
- **Database**: SQL Server
- **Auth**: Passkeys (Fido2.AspNet) + cookie sessions
- **DI**: Built-in Dependency Injection
- **Data Access**: Raw ADO.NET w/ strongly typed queries
- **Docs**: Swagger auto-generated via annotations

## 🛠️ Project Structure
Knowledge-Center-API/  
│  
├── Controllers/ # API endpoints (Log, Auth, etc.)  
├── Services/ # Core logic and validation  
├── Models/ # DTOs and data entities  
├── DataAccess/ # SQL queries and DB wrapper  
├── Middleware/ # Auth / rate limit logic  
├── wwwroot/ # Static hosting (if needed)  
└── Program.cs # App setup + DI + Swagger  

## 🧪 Sample Endpoints

- `GET /api/logs/` — Get all logs
- `GET /api/logs/{id}` — Get a single log
- `POST /api/logs/` — Create new log
- `PUT /api/logs/{id}/tags` — Add or replace tags
- `DELETE /api/kns/{nodeId}/logs` — Remove all logs tied to a Knowledge Node

### Learn (progressive-learning notebooks)

A session is an ordered timeline of markdown entries. Entry type and links are
parsed from the source on every read: `?? ...` is a question, `@answers(<entryId>)`
is a follow-up (which marks that question answered). Learn never creates or edits
Logs: a session's optional `NodeId` is just a label, and an entry's `LogId` only records
the log the web app made from it (cleared if that log is deleted).

- `GET /api/learn/sessions` — List sessions (with entry / open-question counts)
- `POST /api/learn/sessions` — Create a session (`Title`, optional `Topic`, `NodeId`)
- `GET /api/learn/sessions/{id}` — Get a session with its entries in timeline order
- `PUT /api/learn/sessions/{id}` — Update title / topic / Knowledge Node
- `DELETE /api/learn/sessions/{id}` — Delete a session and its entries
- `POST /api/learn/sessions/{id}/entries` — Add an entry (`Source`, optional `BeforeEntryId` to insert above an entry)
- `GET|PUT|DELETE /api/learn/entries/{id}` — Read, edit, or delete one entry
- `PUT /api/learn/entries/{id}/log` — Record the log made from an entry (`LogId`; null or 0 clears it)
- `GET /api/learn/questions/open?sessionId=` — Questions with no follow-up yet
- `GET /api/learn/sessions/{id}/export` — The session as one `.md` file

Schema: `SQL/create_learn_tables.sql`, then `SQL/add_learn_entry_log_link.sql` (both additive; back up `kc_db` before applying).

### Moving things

Moved items keep their ids, so tags, Learn links and child logs/actions come along.
The target must exist and not be archived (400 otherwise).

- `PUT /api/logs/{id}/move` — Move a log to another Knowledge Node (`NodeId`)
- `PUT /api/actions/{id}/move` — Move an action to another Knowledge Node (`KnowledgeNodeId`)
- `PUT /api/knowledge-nodes/{id}/move` — Move a Knowledge Node to another Domain (`DomainId`)

> All endpoints need a signed-in session (a passkey sign-in or demo mode).

## 🧱 Architecture Style

Follows a **layered architecture**:
- Controller → Service → DataAccess
- DTOs separate external contract from internal data shape
- Query files keep SQL logic centralized

## ✅ Auth Flow (passkeys)

There are no passwords. Signing in is a passkey (Face ID, Windows Hello, a fingerprint, a security key), and the session is an HttpOnly cookie (`kc.session`, 180 days, sliding) that lasts only as long as the passkey that started it.

1. `POST /api/auth/login/options` → `{ CeremonyId, Options }`; the browser runs `navigator.credentials.get(Options)`
2. `POST /api/auth/login` with `{ CeremonyId, Credential }` → sets the cookie
3. Every request after that sends the cookie (`credentials: "include"`), and every write also sends an `X-KC: 1` header (the CSRF guard)

Enrolling a passkey is the same two steps on `/api/auth/register/options` and `/api/auth/register`, with a one-time setup code (or while signed in, to add a device). Signed in, `GET /api/auth/passkeys`, `DELETE /api/auth/passkeys/{id}` and `POST /api/auth/setup-code` manage your devices. `POST /api/auth/demo` starts a 30-minute demo session.

**First passkey, or lost every device:** `./deploy/setup-code.sh` prints a setup code from the server (it runs `dotnet Knowledge-Center-API.dll setup-code [username]` on MRTN-LAPPS). Enter it at kc.mortensens.cc/login → "Use a setup code".

**Configuration** (env vars in `kc-api.env` on the host):
- `Passkeys__RelyingPartyId=kc.mortensens.cc` and `Passkeys__Origins__0=https://kc.mortensens.cc`. Passkeys are bound to the RP id; changing it orphans every enrolled passkey. The defaults (`localhost`, `http://localhost:5173`) are for development.
- `KC_KEYS_DIR`: where the cookie encryption keys live. Keep it outside `bin/publish` and keep it across deploys, or everyone gets signed out.

Schema: `SQL/add_passkeys.sql` (drops `Users.PasswordHash`; back up `kc_db` first).

**Local development:** a passkey only works on the origin it was made for, so the web app's `vite dev` must point at a local API (`KC_API_PROXY_TARGET=http://localhost:5131`), not production. In Development, `POST /api/auth/dev-login` signs in without a passkey (it 404s in Production).

## 💡 Planned Enhancements

- Full-text `/search` endpoint across Logs, Nodes, Tags, Domains
- `/stats` endpoint to mimic GitHub-style contribution heatmaps


## 🧪 Tests

```bash
 dotnet test Tests/Knowledge-Center-API.Tests
```

Parser, export and demo-mode tests always run. The database-backed endpoint tests
need `KC_TEST_DB` set to an Npgsql connection string for a **throwaway** database
whose name contains `test` (e.g. `kc_learn_test`); they drop and rebuild its schema,
and refuse to run against any other database name.

## 🧑‍💻 Dev Setup

```bash
 git clone https://github.com/mttmortensen/Knowledge-Center-API.git
 cd Knowledge-Center-API
 dotnet restore
 dotnet build
 dotnet run
 Swagger should be available at:
 📎 http://localhost:7035/kc/swagger/index.html
```

### MIT License — 2025 © Matt Mortensen

---