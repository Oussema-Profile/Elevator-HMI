# Elevator HMI

**A supervision interface for a 3-level elevator, built in C# (WPF) and connected over TCP to a LabVIEW controller.**

![C#](https://img.shields.io/badge/C%23-.NET-512BD4) ![WPF](https://img.shields.io/badge/UI-WPF%20%2F%20XAML-0078D4) ![LabVIEW](https://img.shields.io/badge/Controller-LabVIEW-FFDB00) ![TCP](https://img.shields.io/badge/Protocol-TCP%2FIP-555)

This project connects two worlds that rarely meet in a student or junior portfolio: an industrial-style **controller written in LabVIEW** and a modern **desktop HMI written in C#**. The HMI shows a live building cross-section, lets the user call the elevator from every floor, and reacts to faults such as an emergency stop or a power loss. A built-in **simulator** reproduces the controller, so the project runs on any Windows PC without LabVIEW.

## Demo

> Demo video: **[add the link here after recording, see docs/DEMO_SCRIPT.md]**

| Overview | 
|---|
| ![Elevator HMI overview](docs/screenshots/01-overview.png) |

## What it does

- **Live building view.** A three-storey cross-section with the cabin moving in its shaft, animated doors and a floor indicator on every landing.
- **Buttons where you expect them.** Each landing has its own panel listing the floors reachable from there, plus a button panel inside the cabin. Buttons look and feel real: they sink when pressed, glow while a request is registered and click.
- **A request queue that behaves like a real elevator.** A request made during a trip stays lit and is served afterwards. If someone calls from floor 1 while the cabin goes from the ground floor to floor 2, the cabin stops at floor 1, opens its doors, then continues. Stops are served in the current direction first, then the cabin turns round.
- **Full supervision.** State, position, destination, motor, door, alarm and backup battery are shown live, with a colour theme and alarm banner that follow the state.
- **Fault handling.** Emergency stop, simulated power loss (degraded mode on battery, then evacuation to the ground floor) and reset.
- **Simulation mode.** One checkbox starts a local TCP server running the same state machine as the LabVIEW program.
- **Event log and settings.** Every command and reply is logged; host and port can be changed at run time.

## Technical highlights

| Area | What was done | Where |
|---|---|---|
| **C# / .NET** | Records, pattern matching, `switch` expressions, nullable reference types, async/await end to end | all `.cs` files |
| **WPF and XAML** | Custom `ControlTemplate`s for round illuminated buttons, mushroom emergency stop and cabin doors; triggers; `Viewbox` scaling; styles and resources | `MainWindow.xaml` |
| **Animation** | Cabin glides at constant speed in step with the controller (2 s per floor, 4 s in degraded mode); door, colour and alarm-pulse animations; drop-shadow glow | `MainWindow.xaml.cs` |
| **Networking** | `TcpClient` with timeouts and cancellation, serialised commands with `SemaphoreSlim`, `TcpListener` for the simulator, text protocol | `ElevatorClient.cs`, `MockElevatorServer.cs` |
| **State machines** | 8-state controller with override priorities (power loss over emergency stop over normal operation) | `Models/ElevatorEngine.cs`, `labview/` |
| **Scheduling logic** | Pending-stop list, direction-aware choice of the next stop, stop-on-the-way, automatic fallback when a controller does not support it | `MainWindow.xaml.cs` |
| **Robustness** | Stale-status protection after a command, state names accepted with or without underscores, requests cleared on every fault | `MainWindow.xaml.cs` |
| **Industrial integration** | LabVIEW controller and C# client agree on one documented protocol | `labview/`, protocol below |

## Architecture

```mermaid
flowchart LR
    subgraph HMI["C# WPF application"]
        UI["MainWindow<br/>buttons, building, log"]
        Q["Request queue<br/>and scheduling"]
        C["ElevatorClient<br/>TCP, one command per connection"]
        UI --> Q --> C
    end
    C -- "FLOORn / STOP / POWER / RESET / STATUS" --> L["LabVIEW controller<br/>port 5000"]
    C -. "same protocol" .-> S["Built-in simulator<br/>ElevatorEngine, port 5001"]
    L -- "STATE|..." --> C
    S -. "STATE|..." .-> C
```

The HMI polls `STATUS` every 500 ms and never trusts a single reply: a command is followed by a short hold so that a late, outdated status cannot undo what the user just did.

## Controller state machine

```mermaid
stateDiagram-v2
    [*] --> INIT
    INIT --> ATTENTE
    ATTENTE --> DEPLACEMENT: floor request
    ATTENTE --> PORTE_OUVERTE: request for current floor
    DEPLACEMENT --> PORTE_OUVERTE: floor reached
    PORTE_OUVERTE --> PORTE_FERMEE: after 3 s
    PORTE_FERMEE --> ATTENTE
    ATTENTE --> ARRET_URGENCE: emergency stop
    DEPLACEMENT --> ARRET_URGENCE: emergency stop
    ATTENTE --> MODE_DEGRADE: power loss
    DEPLACEMENT --> MODE_DEGRADE: power loss
    MODE_DEGRADE --> EVACUATION: ground floor reached
    EVACUATION --> INIT: power back
    ARRET_URGENCE --> INIT: reset
```

Priorities: power loss beats emergency stop, which beats normal operation. In degraded mode the cabin goes to the ground floor at half speed with the backup battery.

## Communication protocol

One command per TCP connection, text, terminated by `\r\n`. The reply is one line.

| Command | Reply | Effect |
|---------|-------|--------|
| `PING` | `PONG` | Connection test |
| `FLOOR0`, `FLOOR1`, `FLOOR2` | `ACK\|FLOOR` | Go to a floor |
| `STOP` | `ACK\|STOP` | Emergency stop |
| `POWER` | `ACK\|POWER` | Simulate a power loss |
| `RESET` | `ACK\|RESET` | Reset the elevator |
| `STATUS` | `STATE\|...` | Read the state |
| anything else | `ERROR\|INVALID_COMMAND` | |

```
STATE|<state>|<position>|<destination>|<direction>|<motor>|<door>|<alarm>|<battery>
STATE|DEPLACEMENT|0|2|1|1|0|0|0
```

`position` and `destination` are 0 to 2, `direction` is -1, 0 or 1, and the last four fields are 0 or 1. The HMI accepts state names with or without underscores (`PORTE_OUVERTE` or `PORTEOUVERTE`).

**Stopping on the way.** While moving, the controller accepts a `FLOORn` command for a floor that is ahead on its route and nearer than its destination, and stops there first. If a controller does not support this, the HMI detects that the destination did not change and serves that floor after the current trip.

## Getting started

### Requirements

- Windows 10 or 11
- Visual Studio 2022 or later with the **.NET desktop development** workload, or the .NET SDK that matches `TargetFramework` in `hmi/ElevatorHmi/ElevatorHmi.csproj`
- LabVIEW (version used: [fill in]) only if you want to run the real controller

### Run with the simulator (no LabVIEW needed)

```bash
git clone https://github.com/Oussema-Profile/Elevator-HMI.git
cd Elevator-HMI
dotnet run --project hmi/ElevatorHmi
```

Tick **Mode simulation** at the bottom of the window. Then press any button.

### Run with the LabVIEW controller

1. Open `labview/Untitled Project 2_TCP.lvproj` in LabVIEW and run `Ascenseur.vi`.
2. Start the HMI with **Mode simulation** unticked, host `127.0.0.1`, port `5000`.

### Keyboard

| Key | Action |
|-----|--------|
| `0`, `1`, `2` | Cabin button for ground floor, floor 1, floor 2 |
| `Esc` | Emergency stop |

If a rebuild fails with "file is locked by ElevatorHmi", close the running application first.

## Repository layout

```
hmi/                         C# WPF application
  ElevatorHmi.slnx
  ElevatorHmi.Tests/         MSTest project
  ElevatorHmi/
    App.xaml
    MainWindow.xaml          Layout, button and door templates
    MainWindow.xaml.cs       Polling, request queue, animations
    ElevatorClient.cs        TCP client
    MockElevatorServer.cs    Built-in simulator (TCP server)
    Models/
      ElevatorModels.cs      ElevatorState, ElevatorData
      ElevatorEngine.cs      State machine used by the simulator
labview/                     LabVIEW controller
  Ascenseur.vi               Main VI: TCP server and elevator state machine
  Untitled Project 2_TCP.lvproj   LabVIEW project
  *.ctl                      Custom controls and type definitions
tools/
  ElevatorTcpTest/           TCP test project for the controller protocol
docs/
  screenshots/               Images used in this README
  demo/                      Demo video
  DEMO_SCRIPT.md             How the demo was recorded
```

## Limits and next steps

- The building is fixed at three floors. The floor count could become a setting.
- The queue logic lives in the HMI. Moving it fully into the controller would make it work for several HMIs at once.
- The `ElevatorHmi.Tests` project is set up, but the state machine and the request queue still need proper test cases.
- The code-behind could be split into a view model (MVVM) as the interface grows.

## What I learned

Designing a protocol that two programs in different languages can share; keeping a user interface honest when the data it shows is a little old; modelling an elevator as a state machine with override priorities; and turning a technical dashboard into something that feels like real equipment.

## Author

**Oussema Elloumi** - [LinkedIn](https://www.linkedin.com/in/oussema-elloumi-605b33307/) - [email](oussema.elloumi@enetcom.u-sfax.tn)
