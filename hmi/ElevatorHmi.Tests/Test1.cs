using ElevatorHmi.Models;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ElevatorHmi.Tests;

[TestClass]
public class ElevatorEngineTests
{
    private static readonly ElevatorInputs Idle =
        new(false, false, false, false, false);

    [TestMethod]
    public void FirstTick_GoesFromInitToAttente()
    {
        var engine = new ElevatorEngine();

        var data = engine.Tick(Idle, 0);

        Assert.AreEqual(ElevatorState.Attente, data.State);
    }

    [TestMethod]
    public void GoToFloor2_RunsTheFullCycle()
    {
        var engine = new ElevatorEngine();
        engine.Tick(Idle, 0);                                // INIT -> ATTENTE

        var data = engine.Tick(Idle with { GoFloor2 = true }, 100);
        Assert.AreEqual(ElevatorState.Deplacement, data.State);
        Assert.AreEqual(2, data.Destination);

        data = engine.Tick(Idle, 200);                       // first 100 ms of travel
        Assert.AreEqual(0, data.Position);
        Assert.AreEqual(1, data.Direction);
        Assert.IsTrue(data.Motor);

        data = engine.Tick(Idle, 2100);                      // after 2 s: floor 1
        Assert.AreEqual(1, data.Position);
        Assert.AreEqual(ElevatorState.Deplacement, data.State);

        data = engine.Tick(Idle, 4100);                      // after 4 s: floor 2
        Assert.AreEqual(2, data.Position);
        Assert.AreEqual(ElevatorState.PorteOuverte, data.State);

        data = engine.Tick(Idle, 4200);                      // door open, motor off
        Assert.IsTrue(data.DoorOpen);
        Assert.IsFalse(data.Motor);
        Assert.AreEqual(ElevatorState.PorteOuverte, data.State);

        data = engine.Tick(Idle, 7100);                      // 3 s later: door closes
        Assert.AreEqual(ElevatorState.PorteFermee, data.State);

        data = engine.Tick(Idle, 7200);                      // back to waiting
        Assert.AreEqual(ElevatorState.Attente, data.State);
        Assert.IsFalse(data.DoorOpen);
    }

    [TestMethod]
    public void RequestingCurrentFloor_OpensTheDoorWithoutMoving()
    {
        var engine = new ElevatorEngine();
        engine.Tick(Idle, 0);

        var data = engine.Tick(Idle with { GoGround = true }, 100);

        Assert.AreEqual(ElevatorState.PorteOuverte, data.State);
        Assert.AreEqual(0, data.Position);
    }
    [TestMethod]
    public void EmergencyStop_FreezesElevator()
    {
        var engine = new ElevatorEngine();
        engine.Tick(Idle, 0);                                    // INIT -> ATTENTE

        engine.Tick(Idle with { GoFloor2 = true }, 100);         // -> DEPLACEMENT
        engine.Tick(Idle, 200);

        var data = engine.Tick(Idle with { EmergencyStop = true }, 300);

        Assert.AreEqual(ElevatorState.ArretUrgence, data.State);
        Assert.IsFalse(data.Motor);
        Assert.IsTrue(data.Alarm);
        Assert.AreEqual(0, data.Direction);
    }

    [TestMethod]
    public void PowerLoss_GoesToGroundAndEvacuates()
    {
        var engine = new ElevatorEngine();
        engine.Tick(Idle, 0);                                    // INIT -> ATTENTE
        engine.Tick(Idle with { GoFloor2 = true }, 100);         // -> DEPLACEMENT
        engine.Tick(Idle, 2100);                                 // floor 1
        engine.Tick(Idle, 4100);                                 // floor 2 -> PORTE_OUVERTE

        // power cut from PORTE_OUVERTE
        var cut = Idle with { PowerLoss = true };
        var data = engine.Tick(cut, 4200);
        Assert.AreEqual(ElevatorState.ModeDegrade, data.State);
        Assert.IsTrue(data.Alarm);
        Assert.IsTrue(data.Battery);
        Assert.AreEqual(0, data.Destination);

        data = engine.Tick(cut, 8200);                           // 4 s: floor 1
        Assert.AreEqual(1, data.Position);

        data = engine.Tick(cut, 12200);                          // 4 s: floor 0 -> EVACUATION
        Assert.AreEqual(ElevatorState.Evacuation, data.State);
        Assert.AreEqual(0, data.Position);
        Assert.IsTrue(data.DoorOpen);

        // power restored
        data = engine.Tick(Idle, 12300);
        Assert.AreEqual(ElevatorState.Init, data.State);
    }
}