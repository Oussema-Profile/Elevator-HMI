using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace ElevatorHmi;

public partial class MainWindow : Window
{
    private const double ShaftHeight = 360;
    private const double FloorHeight = 120;
    private const double CabinHeight = 100;
    private const double DoorTravel = 42;

    // Must match the engine: 2 s per floor, 4 s in degraded mode.
    private const int FloorStepMs = 2000;
    private const int FloorStepSlowMs = 4000;

    private readonly ElevatorClient _client = new("127.0.0.1", 5000);
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly Queue<string> _logLines = new();
    private MockElevatorServer? _mockServer;
    private bool _polling;
    private bool _commandInProgress;
    private bool _pulsing;
    private bool? _doorOpen;
    private int _currentFloor = 0;
    private string? _lastState;
    private string? _lastTheme;

    // ---- Call requests ----
    // A pressed button stays lit until the elevator reaches its floor.
    // The engine only reads a destination while it is waiting (ATTENTE),
    // so requests made during a trip are kept here and sent afterwards.
    private readonly List<int> _pending = new();
    private int _activeDestination = -1;   // floor being served, -1 if none
    private long _dispatchHoldUntil;       // ignore stale polls right after sending a command
    private Button[] _callButtons = Array.Empty<Button>();
    private int _cabinTarget = -1;

    public MainWindow()
    {
        InitializeComponent();
        _callButtons = new[]
        {
            BtnFloor0, BtnFloor1, BtnFloor2,
            BtnL0To1, BtnL0To2, BtnL1To0, BtnL1To2, BtnL2To0, BtnL2To1
        };
        PlaceCabinInstantly(0);
        _timer.Tick += Timer_Tick;
        _timer.Start();
        Log("Application démarrée.");
    }

    private async void Timer_Tick(object? sender, EventArgs e)
    {
        await PollAsync();
    }

    // ---------- Colors and labels ----------

    private static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    private static Brush Hex(string hex)
    {
        var brush = new SolidColorBrush(C(hex));
        brush.Freeze();
        return brush;
    }

    private static string FloorName(int floor) => floor switch
    {
        0 => "RDC",
        1 => "Étage 1",
        2 => "Étage 2",
        _ => "?"
    };

    private static string StateLabel(string state) => state switch
    {
        "INIT" => "Initialisation",
        "ATTENTE" => "En attente",
        "DEPLACEMENT" => "En déplacement",
        "PORTE_OUVERTE" => "Porte ouverte",
        "PORTE_FERMEE" => "Porte fermée",
        "ARRET_URGENCE" => "Arrêt d'urgence",
        "MODE_DEGRADE" => "Mode dégradé",
        "EVACUATION" => "Évacuation",
        _ => state
    };

    private static Brush GetStateBrush(string state) => state switch
    {
        "ATTENTE" => Hex("#16A34A"),
        "DEPLACEMENT" => Hex("#2563EB"),
        "PORTE_OUVERTE" or "PORTE_FERMEE" => Hex("#D97706"),
        "ARRET_URGENCE" or "EVACUATION" => Hex("#DC2626"),
        "MODE_DEGRADE" => Hex("#CA8A04"),
        _ => Hex("#475569")
    };

    private static string ThemeColor(string state) => state switch
    {
        "ATTENTE" => "#0F172A",
        "DEPLACEMENT" => "#0B2545",
        "PORTE_OUVERTE" or "PORTE_FERMEE" => "#2B2008",
        "ARRET_URGENCE" or "EVACUATION" => "#3B0D0D",
        "MODE_DEGRADE" => "#2E2508",
        _ => "#1B1D24"
    };

    private static string BannerText(string state) => state switch
    {
        "ARRET_URGENCE" => "⚠  Arrêt d'urgence activé. Utilisez RESET pour relancer l'ascenseur.",
        "MODE_DEGRADE" => "⚠  Perte d'alimentation : mode dégradé sur batterie de secours.",
        "EVACUATION" => "⚠  Évacuation en cours. Les demandes d'étage sont ignorées.",
        _ => string.Empty
    };

    // ---------- Visual effects ----------

    private void SetTheme(string state)
    {
        string hex = ThemeColor(state);
        if (hex == _lastTheme)
            return;
        _lastTheme = hex;
        BgBrush.BeginAnimation(SolidColorBrush.ColorProperty,
            new ColorAnimation(C(hex), TimeSpan.FromMilliseconds(600)));
    }

    private static void SetLed(Ellipse led, bool on, string onHex)
    {
        Color color = C(onHex);
        led.Fill = new SolidColorBrush(on ? color : C("#334155"));
        led.Effect = on
            ? new DropShadowEffect { Color = color, BlurRadius = 14, ShadowDepth = 0, Opacity = 0.9 }
            : null;
    }

    private void SetPulse(bool on)
    {
        if (_pulsing == on)
            return;
        _pulsing = on;
        if (on)
        {
            AlarmBanner.BeginAnimation(OpacityProperty, new DoubleAnimation(1.0, 0.55, TimeSpan.FromMilliseconds(700))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever
            });
        }
        else
        {
            AlarmBanner.BeginAnimation(OpacityProperty, null);
        }
    }

    private void SetDoor(bool open)
    {
        if (_doorOpen == open)
            return;
        _doorOpen = open;
        var duration = TimeSpan.FromMilliseconds(600);
        var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };
        DoorLeftShift.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(open ? -DoorTravel : 0, duration) { EasingFunction = ease });
        DoorRightShift.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(open ? DoorTravel : 0, duration) { EasingFunction = ease });
    }

    private void HighlightFloorLabels(int floor)
    {
        LblFloor0.Foreground = floor == 0 ? Hex("#38BDF8") : Hex("#64748B");
        LblFloor1.Foreground = floor == 1 ? Hex("#38BDF8") : Hex("#64748B");
        LblFloor2.Foreground = floor == 2 ? Hex("#38BDF8") : Hex("#64748B");
    }

    private void ShowCommunicationLost(string logMessage)
    {
        TxtEtat.Text = "Communication perdue";
        StateBadge.Background = Hex("#475569");
        TxtMessage.Text = "⚠  Aucune réponse de l'ascenseur. Vérifiez que le programme LabVIEW est lancé.";
        AlarmBanner.Visibility = Visibility.Visible;
        SetPulse(false);
        SetTheme("LOST");
        if (_lastState != "LOST")
        {
            Log(logMessage);
            _lastState = "LOST";
        }
    }

    // ---------- Polling ----------

    private async Task PollAsync()
    {
        if (_polling)
            return;
        _polling = true;
        try
        {
            string reply = await _client.StatusAsync();
            SetConnected(true);

            if (reply == "ERROR|INVALID_COMMAND")
            {
                ShowCommunicationLost("Le serveur ne connaît pas la commande STATUS.");
                return;
            }

            if (!TryParseStatus(reply, out ElevatorStatus? status) || status is null)
            {
                ShowCommunicationLost("Réponse STATUS invalide : " + reply);
                return;
            }

            ApplyStatus(status);
        }
        catch (Exception ex)
        {
            SetConnected(false);
            ShowCommunicationLost("STATUS -> ERREUR: " + ex.Message);
        }
        finally
        {
            _polling = false;
        }
    }

    private static bool TryParseStatus(string reply, out ElevatorStatus? status)
    {
        status = null;
        string[] fields = reply.Split('|');
        if (fields.Length != 9 || fields[0] != "STATE" || string.IsNullOrWhiteSpace(fields[1]))
            return false;
        if (!int.TryParse(fields[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int position) || position is < 0 or > 2)
            return false;
        if (!int.TryParse(fields[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int destination) || destination is < 0 or > 2)
            return false;
        if (!int.TryParse(fields[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out int direction) || direction is < -1 or > 1)
            return false;
        if (!TryParseBoolean(fields[5], out bool motor) || !TryParseBoolean(fields[6], out bool door) ||
            !TryParseBoolean(fields[7], out bool alarm) || !TryParseBoolean(fields[8], out bool battery))
            return false;

        status = new ElevatorStatus(fields[1], position, destination, direction, motor, door, alarm, battery);
        return true;
    }

    private static bool TryParseBoolean(string value, out bool result)
    {
        result = value switch
        {
            "0" => false,
            "1" => true,
            _ => false
        };
        return value is "0" or "1";
    }

    private void ApplyStatus(ElevatorStatus status)
    {
        _currentFloor = status.Position;
        _lastStatus = status;
        if (status.Etat == "DEPLACEMENT" && status.Moteur && status.Sens != 0)
            _lastDirection = status.Sens;

        if (status.Etat != _lastState)
        {
            Log("État : " + StateLabel(status.Etat));
            _lastState = status.Etat;
        }

        // State badge, background and banner
        TxtEtat.Text = StateLabel(status.Etat);
        StateBadge.Background = GetStateBrush(status.Etat);
        SetTheme(status.Etat);

        string banner = BannerText(status.Etat);
        TxtMessage.Text = banner;
        AlarmBanner.Visibility = banner.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        SetPulse(banner.Length > 0);

        // Values
        TxtPosition.Text = FloorName(status.Position);
        TxtDestination.Text = FloorName(status.Destination);
        TxtMoteur.Text = status.Moteur ? "En marche" : "Arrêté";
        TxtPorte.Text = status.PorteOuverte ? "Ouverte" : "Fermée";
        TxtAlarme.Text = status.Alarme ? "ACTIVE" : "Aucune";
        TxtBatterie.Text = status.BatterieSecours ? "En service" : "Inactive";

        // Glowing indicators
        SetLed(LedMoteur, status.Moteur, "#4ADE80");
        SetLed(LedPorte, status.PorteOuverte, "#FBBF24");
        SetLed(LedAlarme, status.Alarme, "#F87171");
        SetLed(LedBatterie, status.BatterieSecours, "#FACC15");

        // Floor indicators (cabin display and the one beside each landing door)
        string floorText = status.Position == 0 ? "RDC" : status.Position.ToString(CultureInfo.InvariantCulture);
        string arrow = status.Moteur && status.Sens > 0 ? "▲"
            : status.Moteur && status.Sens < 0 ? "▼"
            : string.Empty;
        TxtCabinFloor.Text = floorText;
        TxtCabinArrow.Text = arrow;
        string indicator = (arrow.Length > 0 ? arrow + " " : string.Empty) + floorText;
        TxtInd0.Text = indicator;
        TxtInd1.Text = indicator;
        TxtInd2.Text = indicator;

        SetDoor(status.PorteOuverte);
        HighlightFloorLabels(status.Position);
        MoveCabin(status);

        // Requests: clear what was reached, drop everything on a fault, send the next one.
        ProcessRequests(status);
    }

    // ---------- Cabin animation ----------

    private static double CabinTop(int floor) =>
        ShaftHeight - (floor + 1) * FloorHeight + (FloorHeight - CabinHeight) / 2;

    private void PlaceCabinInstantly(int floor)
    {
        _cabinTarget = floor;
        ElevatorCabin.BeginAnimation(Canvas.TopProperty, null);
        Canvas.SetTop(ElevatorCabin, CabinTop(floor));
    }

    /// <summary>
    /// The engine moves one floor every 2 s. While the motor runs, the cabin glides
    /// towards the next floor over that same time, so it never jumps.
    /// </summary>
    private void MoveCabin(ElevatorStatus status)
    {
        int target = status.Position;
        if (status.Moteur && status.Sens != 0)
            target = Math.Clamp(status.Position + status.Sens, 0, 2);

        if (target == _cabinTarget)
            return;
        _cabinTarget = target;

        bool moving = status.Moteur && status.Sens != 0;
        double destTop = CabinTop(target);
        double current = Canvas.GetTop(ElevatorCabin);
        if (double.IsNaN(current))
            current = destTop;

        if (!moving)
        {
            // Settle on the floor (arrival, reset, power loss...).
            ElevatorCabin.BeginAnimation(Canvas.TopProperty,
                new DoubleAnimation(destTop, TimeSpan.FromMilliseconds(400))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                });
            return;
        }

        int stepMs = status.Etat == "MODE_DEGRADE" ? FloorStepSlowMs : FloorStepMs;
        ElevatorCabin.BeginAnimation(Canvas.TopProperty,
            new DoubleAnimation(current, destTop, TimeSpan.FromMilliseconds(stepMs))
            {
                // Linear between floors; the cabin keeps rolling at constant speed.
                EasingFunction = null
            });
    }

    // ---------- Call buttons (cabin panel and landings) ----------
    //
    // Cabin button N       : stop at floor N.
    // Landing button X->Y  : stop at X (pick-up); once the doors open at X the
    //                        passenger boards and Y becomes a stop (cabin lamp Y).
    // Lamps stay lit until the cabin opens its doors at that floor.

    private readonly Dictionary<int, HashSet<int>> _boardings = new(); // pick-up floor -> destinations
    private ElevatorStatus? _lastStatus;
    private int _lastDirection;                      // last travel direction: +1, -1 or 0
    private (int Floor, int Original)? _redirect;    // intermediate stop waiting for confirmation

    private static bool IsLanding(Button button) => button.Tag?.ToString()?.Contains('>') == true;

    private static (int From, int To) LandingOf(Button button)
    {
        string[] parts = button.Tag!.ToString()!.Split('>');
        return (int.Parse(parts[0], CultureInfo.InvariantCulture),
                int.Parse(parts[1], CultureInfo.InvariantCulture));
    }

    private static int FloorOf(Button button) =>
        int.Parse(button.Tag?.ToString() ?? "-1", CultureInfo.InvariantCulture);

    private Button CabinButton(int floor) => floor switch { 0 => BtnFloor0, 1 => BtnFloor1, _ => BtnFloor2 };

    private Button? LandingButton(int pickup, int to) =>
        _callButtons.FirstOrDefault(b => IsLanding(b) && LandingOf(b) == (pickup, to));

    private static string ButtonLabel(Button button)
    {
        if (IsLanding(button))
        {
            var (pickup, to) = LandingOf(button);
            return "palier " + FloorName(pickup) + " → " + FloorName(to);
        }
        return "cabine → " + FloorName(FloorOf(button));
    }

    private void SetLit(Button button, bool lit) => ButtonState.SetIsLit(button, lit);

    private void ClearAllRequests()
    {
        _pending.Clear();
        _boardings.Clear();
        _redirect = null;
        _activeDestination = -1;
        foreach (Button b in _callButtons)
            SetLit(b, false);
        UpdateQueueText();
    }

    /// <summary>Forget everything linked to a floor (used when a command failed).</summary>
    private void DropRequestsFor(int floor)
    {
        _pending.Remove(floor);
        SetLit(CabinButton(floor), false);
        if (_boardings.Remove(floor, out HashSet<int>? dests))
            foreach (int to in dests)
                if (LandingButton(floor, to) is { } landing)
                    SetLit(landing, false);
    }

    private bool CanAcceptRequests(out string reason)
    {
        reason = string.Empty;
        switch (_lastState)
        {
            case null:
            case "LOST":
                reason = "pas de communication avec l'ascenseur";
                return false;
            case "INIT":
                reason = "initialisation en cours";
                return false;
            case "ARRET_URGENCE":
                reason = "arrêt d'urgence actif";
                return false;
            case "MODE_DEGRADE":
            case "EVACUATION":
                reason = "mode dégradé / évacuation";
                return false;
            default:
                return true;
        }
    }

    private void CallButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button button)
            RequestFromButton(button);
    }

    private bool IsParkedAt(int floor) =>
        _lastStatus is { } s &&
        !s.Moteur &&
        s.Position == floor &&
        s.Etat is "ATTENTE" or "PORTE_OUVERTE" or "PORTE_FERMEE" &&
        _redirect == null &&
        (_activeDestination == -1 || _activeDestination == floor);

    private void Feedback(string text, string colorHex)
    {
        TxtFeedback.Foreground = Hex(colorHex);
        TxtFeedback.Text = text;
    }

    private void RequestFromButton(Button button)
    {
        if (!CanAcceptRequests(out string reason))
        {
            Feedback("✖  Demande ignorée : " + reason + ".", "#F87171");
            return;
        }

        // A real button stays lit once pressed; pressing again does nothing.
        if (ButtonState.GetIsLit(button))
            return;

        if (IsLanding(button))
        {
            var (pickup, to) = LandingOf(button);
            Log("Appel : " + ButtonLabel(button));

            if (IsParkedAt(pickup))
            {
                // The cabin is already here: the passenger gets in at once.
                _ = PulseLampAsync(button);
                Board(to);
                Feedback("●  " + FloorName(to) + " : passager à bord.", "#FBBF24");
            }
            else
            {
                SetLit(button, true);
                if (!_boardings.TryGetValue(pickup, out HashSet<int>? set))
                    _boardings[pickup] = set = new HashSet<int>();
                set.Add(to);
                AddStop(pickup);
                Feedback("●  " + FloorName(pickup) + " → " + FloorName(to) + " enregistré. L'ascenseur arrive.", "#FBBF24");
            }
        }
        else
        {
            int floor = FloorOf(button);
            SetLit(button, true);
            Log("Appel : " + ButtonLabel(button));
            AddStop(floor);
            Feedback("●  " + FloorName(floor) + " enregistré.", "#FBBF24");
        }

        UpdateQueueText();
    }

    private async Task PulseLampAsync(Button button)
    {
        SetLit(button, true);
        await Task.Delay(700);
        SetLit(button, false);
    }

    /// <summary>A passenger is inside and chooses a destination.</summary>
    private void Board(int destination)
    {
        SetLit(CabinButton(destination), true);
        AddStop(destination);
    }

    // ---------- Stops ----------

    private bool CanStopOnTheWay(int floor, out int original)
    {
        original = _activeDestination;
        if (_lastStatus is not { } s || s.Etat != "DEPLACEMENT" || !s.Moteur)
            return false;
        if (_activeDestination == -1 || _redirect != null || _commandInProgress)
            return false;

        int direction = Math.Sign(_activeDestination - s.Position);
        if (direction == 0)
            return false;

        bool ahead = direction * (floor - s.Position) >= 1;
        bool nearer = direction * (floor - _activeDestination) < 0;
        return ahead && nearer;
    }

    private void AddStop(int floor)
    {
        if (floor == _activeDestination || _pending.Contains(floor))
            return;

        // On the way: stop there first, then carry on to the original destination.
        if (CanStopOnTheWay(floor, out int original))
        {
            _redirect = (floor, original);
            _pending.Insert(0, original);
            _activeDestination = floor;
            _dispatchHoldUntil = Environment.TickCount64 + 1500;
            Log("Arrêt intermédiaire : " + FloorName(floor) + " avant " + FloorName(original));
            _ = RedirectAsync(floor, original);
            return;
        }

        _pending.Add(floor);
    }

    private async Task RedirectAsync(int floor, int original)
    {
        bool ok = await RunCommandAsync("FLOOR" + floor, () => _client.GoToFloorAsync(floor));
        if (!ok)
            RevertRedirect(floor, original, "commande non envoyée");
    }

    /// <summary>The controller kept its old destination: serve the floor later, as a normal stop.</summary>
    private void RevertRedirect(int floor, int original, string why)
    {
        Log("Arrêt intermédiaire non appliqué (" + why + ") : " + FloorName(floor) + " sera servi après le trajet.");
        _redirect = null;
        if (_activeDestination == floor)
        {
            _activeDestination = original;
            _pending.Remove(original);
        }
        if (floor != _activeDestination && !_pending.Contains(floor))
            _pending.Add(floor);
        UpdateQueueText();
    }

    /// <summary>Doors are open at 'floor': lamps go out and waiting passengers board.</summary>
    private void ArriveAt(int floor)
    {
        if (_activeDestination == floor)
        {
            Log("Arrivé : " + FloorName(floor));
            _activeDestination = -1;
        }
        if (_redirect is { } r && r.Floor == floor)
            _redirect = null;

        _pending.Remove(floor);
        SetLit(CabinButton(floor), false);

        if (_boardings.Remove(floor, out HashSet<int>? dests))
        {
            foreach (int to in dests)
            {
                if (LandingButton(floor, to) is { } landing)
                    SetLit(landing, false);
                Log("Passager monté en " + FloorName(floor) + " → " + FloorName(to));
                Board(to);
            }
        }
    }

    /// <summary>
    /// Next stop: keep going in the current direction while there are stops ahead
    /// (like a real elevator), then turn round.
    /// </summary>
    private int ChooseNext(int position)
    {
        if (_pending.Contains(position))
            return position;

        if (_lastDirection != 0)
        {
            List<int> ahead = _pending.Where(f => Math.Sign(f - position) == _lastDirection).ToList();
            if (ahead.Count > 0)
                return ahead.OrderBy(f => Math.Abs(f - position)).First();
        }

        return _pending.OrderBy(f => Math.Abs(f - position)).ThenBy(f => _pending.IndexOf(f)).First();
    }

    /// <summary>
    /// Runs on every status update. Order matters:
    /// 1. faults wipe all requests; 2. doors open = arrival; 3. check an intermediate stop
    /// was accepted; 4. send the next stop when the elevator is idle.
    /// </summary>
    private void ProcessRequests(ElevatorStatus status)
    {
        long now = Environment.TickCount64;

        // 1. Emergency stop, power loss, evacuation, reset: nothing is served any more.
        if (status.Etat is "ARRET_URGENCE" or "MODE_DEGRADE" or "EVACUATION" or "INIT")
        {
            if (_pending.Count > 0 || _boardings.Count > 0 || _activeDestination != -1 ||
                _callButtons.Any(b => ButtonState.GetIsLit(b)))
                ClearAllRequests();
            return;
        }

        // 2. Doors open: this floor is reached.
        if (status.Etat == "PORTE_OUVERTE" && !status.Moteur)
            ArriveAt(status.Position);

        // 3. Did the controller accept the intermediate stop?
        if (_redirect is { } redirect && now >= _dispatchHoldUntil)
        {
            if (status.Etat == "DEPLACEMENT" && status.Destination != redirect.Floor)
                RevertRedirect(redirect.Floor, redirect.Original, "le contrôleur a gardé sa destination");
            else
                _redirect = null;
        }

        // The engine left ATTENTE right after a command; still waiting means it was not taken.
        if (status.Etat == "ATTENTE" && _activeDestination != -1 && !_commandInProgress &&
            now >= _dispatchHoldUntil)
        {
            _pending.Insert(0, _activeDestination);
            _activeDestination = -1;
            _redirect = null;
        }

        // 4. Idle: send the next stop.
        if (status.Etat == "ATTENTE" && _activeDestination == -1 && !_commandInProgress &&
            now >= _dispatchHoldUntil && _pending.Count > 0)
        {
            int next = ChooseNext(status.Position);
            _pending.Remove(next);
            _activeDestination = next;
            if (Math.Sign(next - status.Position) != 0)
                _lastDirection = Math.Sign(next - status.Position);
            _dispatchHoldUntil = now + 1500;
            _ = DispatchFloorAsync(next);
        }

        UpdateQueueText();
    }

    private async Task DispatchFloorAsync(int floor)
    {
        bool ok = await RunCommandAsync("FLOOR" + floor, () => _client.GoToFloorAsync(floor));
        if (!ok)
        {
            // Command refused or lost: release the lamps so the user can press again.
            if (_activeDestination == floor)
                _activeDestination = -1;
            DropRequestsFor(floor);
            UpdateQueueText();
        }
    }

    private void UpdateQueueText()
    {
        var parts = new List<string>();
        if (_activeDestination != -1)
            parts.Add("en route : " + FloorName(_activeDestination));
        if (_pending.Count > 0)
            parts.Add("ensuite : " + string.Join(" → ", _pending.Select(FloorName)));
        TxtQueue.Text = "File d'attente : " + (parts.Count == 0 ? "vide" : string.Join("   |   ", parts));
    }

    // ---------- Button feel ----------

    private void PressSound_Down(object sender, MouseButtonEventArgs e)
    {
        if (ChkSound.IsChecked == true)
            System.Media.SystemSounds.Asterisk.Play();
    }

    // ---------- Commands ----------

    private static string CommandLabel(string command) => command switch
    {
        "FLOOR0" => "Aller au RDC",
        "FLOOR1" => "Aller à l'étage 1",
        "FLOOR2" => "Aller à l'étage 2",
        "STOP" => "Arrêt d'urgence",
        "POWER" => "Perte d'alimentation",
        "RESET" => "Réinitialisation",
        _ => command
    };

    private async void BtnStop_Click(object sender, RoutedEventArgs e) => await RunFaultCommandAsync("STOP", () => _client.StopAsync());
    private async void BtnPower_Click(object sender, RoutedEventArgs e) => await RunFaultCommandAsync("POWER", () => _client.PowerAsync());
    private async void BtnReset_Click(object sender, RoutedEventArgs e) => await RunFaultCommandAsync("RESET", () => _client.ResetAsync());

    private async Task RunFaultCommandAsync(string command, Func<Task<string>> action)
    {
        bool ok = await RunCommandAsync(command, action);
        if (ok)
            ClearAllRequests();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.OriginalSource is TextBox)
            return;

        switch (e.Key)
        {
            case Key.D0:
            case Key.NumPad0:
                e.Handled = true;
                RequestFromButton(BtnFloor0);
                break;
            case Key.D1:
            case Key.NumPad1:
                e.Handled = true;
                RequestFromButton(BtnFloor1);
                break;
            case Key.D2:
            case Key.NumPad2:
                e.Handled = true;
                RequestFromButton(BtnFloor2);
                break;
            case Key.Escape:
                e.Handled = true;
                _ = RunFaultCommandAsync("STOP", () => _client.StopAsync());
                break;
        }
    }

    private async Task<bool> RunCommandAsync(string command, Func<Task<string>> action)
    {
        if (_commandInProgress)
            return false;
        _commandInProgress = true;
        SetCommandButtons(false);
        bool ok = false;
        try
        {
            TxtFeedback.Foreground = Hex("#94A3B8");
            TxtFeedback.Text = "⏳  " + CommandLabel(command) + " en cours d'envoi…";
            LogCommand(command);
            string reply = await action();
            SetConnected(true);
            LogReply(command, reply);

            ok = reply.StartsWith("ACK", StringComparison.Ordinal);
            TxtFeedback.Foreground = Hex(ok ? "#4ADE80" : "#F87171");
            TxtFeedback.Text = (ok ? "✔  " : "✖  ") + CommandLabel(command) + (ok ? " : commande acceptée." : " : " + reply);
        }
        catch (Exception ex)
        {
            SetConnected(false);
            LogReply(command, "ERREUR: " + ex.Message);
            TxtFeedback.Foreground = Hex("#F87171");
            TxtFeedback.Text = "✖  " + CommandLabel(command) + " : pas de réponse de l'ascenseur.";
        }
        finally
        {
            _commandInProgress = false;
            SetCommandButtons(true);
        }
        return ok;
    }

    private void SetCommandButtons(bool enabled)
    {
        BtnStop.IsEnabled = enabled;
        BtnPower.IsEnabled = enabled;
        BtnReset.IsEnabled = enabled;
        BtnApplySettings.IsEnabled = enabled;
        ChkSimulation.IsEnabled = enabled;
    }

    // ---------- Settings ----------

    private async void BtnApplySettings_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!int.TryParse(TxtPort.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int port) || port is < 1 or > 65535)
                throw new FormatException("Le port doit être compris entre 1 et 65535.");
            if (string.IsNullOrWhiteSpace(TxtHost.Text))
                throw new FormatException("L'hôte est obligatoire.");
            _client.UpdateEndpoint(TxtHost.Text.Trim(), port);
            Log("Paramètres appliqués : " + TxtHost.Text.Trim() + ":" + port);
            await PollAsync();
        }
        catch (Exception ex)
        {
            Log("Paramètres -> ERREUR: " + ex.Message);
        }
    }

    private async void ChkSimulation_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded)
            return;
        try
        {
            if (ChkSimulation.IsChecked == true)
            {
                _mockServer ??= new MockElevatorServer();
                await _mockServer.StartAsync();
                _client.UpdateEndpoint("127.0.0.1", MockElevatorServer.DefaultPort);
                Log("Mode simulation activé : 127.0.0.1:5001");
            }
            else
            {
                _client.UpdateEndpoint(TxtHost.Text.Trim(), int.Parse(TxtPort.Text, CultureInfo.InvariantCulture));
                Log("Mode simulation désactivé.");
            }
            ClearAllRequests();
            await PollAsync();
        }
        catch (Exception ex)
        {
            Log("Mode simulation -> ERREUR: " + ex.Message);
        }
    }

    // ---------- Connection and log ----------

    private void SetConnected(bool connected)
    {
        LedConn.Fill = connected ? Brushes.LimeGreen : Brushes.Red;
        LedConn.Effect = new DropShadowEffect
        {
            Color = connected ? Colors.LimeGreen : Colors.Red,
            BlurRadius = 10,
            ShadowDepth = 0,
            Opacity = 0.9
        };
        TxtConn.Text = connected ? "Connecté" : "Déconnecté";
    }

    private void LogCommand(string command) => Log("-> " + command);
    private void LogReply(string command, string reply) => Log("<- " + command + " : " + reply);

    private void Log(string message)
    {
        string line = DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + "  " + message;
        _logLines.Enqueue(line);
        while (_logLines.Count > 200)
            _logLines.Dequeue();
        TxtLog.Text = string.Join(Environment.NewLine, _logLines) + Environment.NewLine;
        TxtLog.ScrollToEnd();
    }

    private async void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        _timer.Stop();
        try
        {
            _client.Dispose();
            if (_mockServer is not null)
                await _mockServer.DisposeAsync();
        }
        catch (Exception ex)
        {
            Log("Arrêt -> ERREUR: " + ex.Message);
        }
    }
}

/// <summary>
/// Attached property used by the button template to show the lit
/// (request registered) state of a call button.
/// </summary>
public static class ButtonState
{
    public static readonly DependencyProperty IsLitProperty =
        DependencyProperty.RegisterAttached(
            "IsLit", typeof(bool), typeof(ButtonState),
            new FrameworkPropertyMetadata(false));

    public static bool GetIsLit(DependencyObject obj) => (bool)obj.GetValue(IsLitProperty);
    public static void SetIsLit(DependencyObject obj, bool value) => obj.SetValue(IsLitProperty, value);
}