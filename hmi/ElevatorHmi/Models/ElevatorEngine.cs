namespace ElevatorHmi.Models;

public record ElevatorInputs(
    bool GoGround, bool GoFloor1, bool GoFloor2,
    bool EmergencyStop, bool PowerLoss);

public class ElevatorEngine
{
    private const int FloorStepMs = 2000;
    private const int FloorStepSlowMs = 4000; // MODE_DEGRADE
    private const int DoorOpenMs = 3000;

    private long _tRef;

    public ElevatorData Data { get; private set; } = Initial();

    private static ElevatorData Initial() => new(
        ElevatorState.Init, 0, 0, 0, false, false, false, false, "");

    public ElevatorData Tick(ElevatorInputs input, long nowMs)
    {
        // --- Overrides (same priority as in LabVIEW) ---
        bool normalState =
            Data.State >= ElevatorState.Attente &&
            Data.State <= ElevatorState.PorteFermee;

        bool powerCut = input.PowerLoss && normalState;
        bool emergency = input.EmergencyStop
                      && normalState
                      && !input.PowerLoss;

        if (powerCut)
        {
            _tRef = nowMs;

            Data = Data with
            {
                State = ElevatorState.ModeDegrade,
                Alarm = true,
                Battery = true,
                Motor = true,
                Destination = 0
            };

            return Data;
        }

        if (emergency)
        {
            Data = Data with
            {
                State = ElevatorState.ArretUrgence,
                Motor = false,
                Alarm = true,
                Direction = 0,
                Message = "Arrêt d'urgence"
            };

            return Data;
        }

        // --- Intermediate stop (NEW) ---
        // While moving, a request for a floor that is still ahead on the current
        // route and nearer than the destination makes the elevator stop there first.
        if (Data.State == ElevatorState.Deplacement)
        {
            int requested = input.GoFloor2 ? 2
                          : input.GoFloor1 ? 1
                          : input.GoGround ? 0
                          : -1;

            if (requested >= 0 && CanStopOnTheWay(requested))
                Data = Data with { Destination = requested };
        }

        // --- State machine ---
        Data = Data.State switch
        {
            ElevatorState.Init => Data with
            {
                State = ElevatorState.Attente,
                Position = 0,
                Destination = 0,
                Direction = 0,
                Motor = false,
                DoorOpen = false,
                Alarm = false,
                Battery = false,
                Message = ""
            },

            ElevatorState.Attente => HandleWaiting(input, nowMs),

            ElevatorState.Deplacement => HandleMoving(
                nowMs,
                FloorStepMs,
                ElevatorState.Deplacement,
                ElevatorState.PorteOuverte),

            ElevatorState.PorteOuverte => HandleDoorOpen(nowMs),

            ElevatorState.PorteFermee => Data with
            {
                DoorOpen = false,
                State = ElevatorState.Attente
            },

            ElevatorState.ArretUrgence => Data, // Stays here

            ElevatorState.ModeDegrade => HandleMoving(
                nowMs,
                FloorStepSlowMs,
                ElevatorState.ModeDegrade,
                ElevatorState.Evacuation),

            ElevatorState.Evacuation => HandleEvacuation(input),

            _ => Data
        };

        return Data;
    }

    // True when 'floor' is ahead of the cabin (in its direction of travel)
    // and strictly before the current destination.
    private bool CanStopOnTheWay(int floor)
    {
        int direction = Math.Sign(Data.Destination - Data.Position);
        if (direction == 0)
            return false;

        bool ahead = direction * (floor - Data.Position) >= 1;
        bool nearerThanDestination = direction * (floor - Data.Destination) < 0;
        return ahead && nearerThanDestination;
    }

    private ElevatorData HandleWaiting(ElevatorInputs input, long nowMs)
    {
        bool pressed =
            input.GoGround ||
            input.GoFloor1 ||
            input.GoFloor2;

        if (!pressed)
            return Data;

        int destination = input.GoFloor2 ? 2
                       : input.GoFloor1 ? 1
                       : 0;

        _tRef = nowMs;

        return Data with
        {
            Destination = destination,
            State = destination == Data.Position
                ? ElevatorState.PorteOuverte
                : ElevatorState.Deplacement
        };
    }

    private ElevatorData HandleMoving(
        long nowMs,
        int stepMs,
        ElevatorState ifMoving,
        ElevatorState ifArrived)
    {
        int direction = Math.Sign(Data.Destination - Data.Position);
        int position = Data.Position;

        if (nowMs - _tRef >= stepMs)
        {
            position += direction;
            _tRef = nowMs;
        }

        bool arrived = position == Data.Destination;

        // Open the doors immediately when evacuation reaches Ground Floor.
        if (arrived && ifArrived == ElevatorState.Evacuation)
        {
            return Data with
            {
                Direction = 0,
                Motor = false,
                Position = position,
                Destination = Data.Destination,
                State = ElevatorState.Evacuation,
                DoorOpen = true,
                Message = "Mode dégradé - Hors service"
            };
        }

        return Data with
        {
            Direction = direction,
            Motor = true,
            Position = position,
            Destination = Data.Destination,
            State = arrived ? ifArrived : ifMoving
        };
    }

    private ElevatorData HandleDoorOpen(long nowMs) => Data with
    {
        Motor = false,
        Direction = 0,
        DoorOpen = true,
        State = nowMs - _tRef >= DoorOpenMs
            ? ElevatorState.PorteFermee
            : ElevatorState.PorteOuverte
    };

    private ElevatorData HandleEvacuation(ElevatorInputs input) => Data with
    {
        Motor = false,
        Direction = 0,
        DoorOpen = true,
        Message = "Mode dégradé - Hors service",
        State = input.PowerLoss
            ? ElevatorState.Evacuation
            : ElevatorState.Init
    };
}