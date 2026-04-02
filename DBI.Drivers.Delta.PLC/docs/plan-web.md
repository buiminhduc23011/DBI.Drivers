# DBI Web UI - React + Ant Design Implementation Plan

## Context

DBI is an industrial connectivity platform (WPF desktop app) that bridges OT devices to IT systems. The current UI is built with WPF + HandyControl + CommunityToolkit.Mvvm. This plan creates a **web-based UI** using React + Ant Design (dark theme) that replicates all existing functionality and communicates with a new ASP.NET Core backend API layer.

**Style direction**: Dark mode, minimalist industrial dashboard inspired by SCADA/HMI interfaces. Glassmorphism for overlays, Bento grid for dashboard cards, 150-300ms transitions, accessibility-first. Based on analysis of [ui-ux-pro-max-skill](https://github.com/nextlevelbuilder/ui-ux-pro-max-skill).

---

## Architecture

```
DBI.WebUI (React 18 + TypeScript + Ant Design 5)
  |--- REST API (CRUD) ---|
  |--- SignalR (realtime) -|
                           v
            DBI.Server.Web (ASP.NET Core 8 host)
                           |
            DBI.Server.Core (TagEngine, PollingScheduler, DriverFactory)
                           |
            DBI.Server.Drivers (Modbus, Delta, Omron, S7, Simulation)
```

---

## Phase 1: Backend API — `DBI.Server.Web`

**New project**: `DBI.Server/src/DBI.Server.Web/DBI.Server.Web.csproj` (net8.0)

### 1.1 Move shared config models to Core
Move `ProjectConfig`, `ChannelConfig`, `DeviceConfig`, `TagConfig` from `DBI.Server.UI/Services/ProjectService.cs` → `DBI.Server.Core/Models/` so both WPF and Web can share them.

### 1.2 DI Registration in `Program.cs`
```
TagEngine (singleton), DriverFactory (singleton), PollingScheduler (singleton)
ProjectManager (singleton) — new, manages project tree state server-side
SignalR hub, CORS for dev server
```

### 1.3 REST Controllers

| Controller | Endpoints |
|---|---|
| `ProjectController` | `GET/PUT /api/project`, `POST /api/project/load`, `POST /api/project/save` |
| `ChannelController` | CRUD `/api/channels` |
| `DeviceController` | CRUD `/api/channels/{channelId}/devices` |
| `TagController` | CRUD `/api/devices/{deviceId}/tags`, `POST /api/tags/{id}/write` |
| `RuntimeController` | `POST /api/runtime/start\|stop`, `GET /api/runtime/status` |
| `TagValueController` | `GET /api/tagvalues`, `GET /api/tagvalues/{tagId}` |
| `EventLogController` | `GET /api/logs`, `DELETE /api/logs` |

### 1.4 SignalR Hub — `/hubs/dbi`

Server→Client: `TagValueUpdated`, `TagValuesUpdated`, `LogEvent`, `ServerStatusChanged`
Client→Server: `ReadTag`, `WriteTag`

**Key service**: `TagValueBroadcaster` subscribes to `TagEngine.OnTagsChanged`, batches updates (100ms debounce), broadcasts via hub.

### 1.5 Files to create
```
DBI.Server/src/DBI.Server.Web/
  DBI.Server.Web.csproj
  Program.cs
  Controllers/ (7 files)
  Hubs/DbiHub.cs
  Services/ProjectManager.cs, TagValueBroadcaster.cs, SignalRLogSink.cs
  Models/Dtos.cs
  appsettings.json
```

**Critical reference files**:
- `DBI.Server.Core/Engine/TagEngine.cs` — event subscription pattern
- `DBI.Server.UI/ViewModels/MainViewModel.cs` — orchestration logic to replicate
- `DBI.Server.UI/Services/ProjectService.cs` — config models + import/export

---

## Phase 2: React App Scaffolding — `DBI.WebUI`

**New directory**: `DBI.WebUI/` at repo root (Vite + React + TypeScript)

### 2.1 Dependencies
- `react`, `react-dom`, `typescript`
- `antd` (5.x), `@ant-design/icons`
- `@microsoft/signalr`
- `zustand` (state management — minimal boilerplate, selector-based re-renders for high-frequency tag updates)
- `axios`, `dayjs`

### 2.2 Dark Theme
```typescript
// theme/darkTheme.ts
algorithm: theme.darkAlgorithm
colorPrimary: '#1668dc'      // Industrial blue
colorBgContainer: '#141414'
colorBgElevated: '#1f1f1f'
```

Quality colors: Good `#52c41a`, Bad `#ff4d4f`, Uncertain `#faad14`, NotConnected `#8c8c8c`

### 2.3 Vite Config
Dev proxy: `/api` → `http://localhost:5000`, `/hubs` → `ws://localhost:5000`

---

## Phase 3: Project Tree + CRUD

### 3.1 Zustand stores
- `projectStore` — project tree, selectedNode, CRUD actions (call REST API)
- `runtimeStore` — server status, start/stop
- `uiStore` — panel visibility, drawer states, filter text

### 3.2 Components
- `ProjectTree` — antd `<Tree>` with drag-and-drop, context menu (right-click → add/delete)
- `TreeToolbar` — Add Channel / Device / Tag / Delete buttons
- `AddChannelModal`, `AddDeviceModal`, `AddTagModal` — antd `<Modal>` with `<Form>`

---

## Phase 4: Tag List + Detail Pane

### 4.1 TagListTable
- antd `<Table>` with columns: Name, Address, DataType, Access, ScanRate, Description
- Filtered by selected tree node context
- Empty state: icon + "No tags found" + Add Tag button

### 4.2 DetailPane
- Conditional rendering by node type (Channel/Device/Tag/TagGroup)
- antd `<Form>` with inline editing, auto-submit on blur
- Protocol `<Select>`, DataType `<Select>`, IP/Port inputs
- Properties organized by category: General, Configuration, Status, Runtime

---

## Phase 5: Real-Time — SignalR Integration

### 5.1 SignalR client (`signalr/dbiConnection.ts`)
Singleton `HubConnection` with auto-reconnect [0, 2s, 5s, 10s, 30s]

### 5.2 Zustand stores for real-time
- `tagValueStore` — `Map<string, TagValueDto>`, updated via SignalR events
- `eventLogStore` — circular buffer (max 1000 entries)

### 5.3 Custom hooks
- `useTagValues()` — subscribes to `TagValuesUpdated`
- `useServerStatus()` — subscribes to `ServerStatusChanged`
- `useEventLog()` — subscribes to `LogEvent`

---

## Phase 6: Tag Monitor + Event Log

### 6.1 EventLogTable (bottom panel)
- antd `<Table>` with columns: Time, Type (colored `<Tag>`), Source, Message
- Type badges: Info (blue), Success (green), Warning (yellow), Error (red)
- Clear + Export toolbar

### 6.2 TagMonitorDrawer (slide from right, width 800px)
- Statistics bar: Total / Good / Bad counts with antd `<Statistic>`
- Filter input (search by name/address)
- antd `<Table>`: TagName, Device, Address, Value (bold), Quality (badge), Timestamp, Error
- Real-time updates from `tagValueStore`

---

## Phase 7: Quick Client + Runtime Controls

### 7.1 QuickClientDrawer (width 480px)
- Selected tag display
- Read Tag button → calls `ReadTag` via SignalR
- Write value input + Write Tag button
- Polling toggle with interval slider (100-60000ms)

### 7.2 Toolbar wiring
- Start/Stop buttons → `POST /api/runtime/start|stop`
- Save/Load → `POST /api/project/save|load`
- Status badge updates via SignalR `ServerStatusChanged`

---

## Phase 8: Polish + Production

- Keyboard navigation (tree arrows, Tab through form fields)
- Loading skeletons, error boundaries
- Vite production build → `DBI.Server.Web/wwwroot/`
- ASP.NET SPA fallback: `MapFallbackToFile("index.html")`
- Update `CLAUDE.md` with new build/run commands

---

## Frontend File Structure

```
DBI.WebUI/src/
  main.tsx, App.tsx
  api/          — axiosClient.ts, projectApi.ts, channelApi.ts, deviceApi.ts, tagApi.ts, runtimeApi.ts
  signalr/      — dbiConnection.ts, useTagValues.ts, useEventLog.ts, useServerStatus.ts
  stores/       — projectStore.ts, runtimeStore.ts, tagValueStore.ts, eventLogStore.ts, uiStore.ts
  types/        — index.ts (TS interfaces matching backend DTOs)
  components/
    layout/     — AppLayout.tsx, AppHeader.tsx, AppStatusBar.tsx
    tree/       — ProjectTree.tsx, TreeToolbar.tsx
    taglist/    — TagListTable.tsx
    detail/     — DetailPane.tsx, ChannelDetail.tsx, DeviceDetail.tsx, TagDetail.tsx
    eventlog/   — EventLogTable.tsx
    monitor/    — TagMonitorDrawer.tsx, TagMonitorStats.tsx
    quickclient/— QuickClientDrawer.tsx
    modals/     — AddChannelModal.tsx, AddDeviceModal.tsx, AddTagModal.tsx
  theme/        — darkTheme.ts
  utils/        — qualityColor.ts, protocolIcons.ts
  styles/       — global.css
```

## WPF → Ant Design Component Mapping

| WPF | Ant Design | Notes |
|---|---|---|
| TreeView | `<Tree>` | Controlled mode with `selectedKeys`, `expandedKeys` |
| DataGrid | `<Table>` | Sortable columns, `dataSource` prop |
| PropertyGrid | `<Descriptions>` + `<Form>` | Read-only ↔ editable toggle |
| Toolbar | `<Space>` + `<Button>` in `<Layout.Header>` | |
| Status badge | `<Badge>` + `<Tag>` | `<Badge status="processing">` |
| Floating window | `<Drawer>` | Slide from right |
| Menu bar | `<Menu mode="horizontal">` | File/Edit/View/Runtime/Help |
| Modal dialogs | `<Modal>` | For add/delete confirmations |
| GridSplitter | `allotment` or CSS `resize` | Resizable panels |

## Verification

1. `dotnet build DBI.Server/DBI.Server.sln` — ensure Web project compiles
2. `cd DBI.WebUI && npm run dev` — React dev server starts
3. Create channel → device → tag via tree UI, verify REST calls succeed
4. Start server → verify SignalR connection, tag values stream to monitor
5. Save/Load project → verify JSON persistence
6. Test all CRUD: add, edit (inline), delete for channels/devices/tags
7. Verify dark theme renders correctly across all components
