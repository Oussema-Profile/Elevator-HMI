namespace ElevatorHmi.Models;

public enum ElevatorState
{
    Init, Attente, Deplacement, PorteOuverte,
    PorteFermee, ArretUrgence, ModeDegrade, Evacuation
}

public record ElevatorData(
    ElevatorState State,
    int Position,
    int Destination,
    int Direction,        // -1 down, 0 stopped, +1 up
    bool Motor,
    bool DoorOpen,
    bool Alarm,
    bool Battery,
    string Message);