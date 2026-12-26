#nullable enable
using System;
using System.Collections;
using System.Linq;
using BigAmbitions.DayNightCycle;
using BigAmbitions.Items;
using GleyTrafficSystem;
using Helpers;
using HarmonyLib;
using Player.HUD.SmartphoneUI;
using PlayerActivity;
using Timemachine;

namespace DrivenRides
{
    internal static class Patches
    {
        private const string HarmonyId = "drivenrides.mod";
        private static Harmony? harmony;

        public static void Apply()
        {
            if (harmony != null) return;
            harmony = new Harmony(HarmonyId);
            Log.Info($"Harmony {typeof(Harmony).Assembly.GetName().Version}.");

            Patch(typeof(TaxiSystem), "TravelCoroutine", new[] { typeof(EntityController), typeof(float) }, nameof(TravelPrefix), prefix: true);
            Patch(typeof(PrivateDriverVehicle), "Update", Type.EmptyTypes, nameof(DriverUpdatePrefix), prefix: true);
            Patch(typeof(GameManager), "RunMainGameTick", new[] { typeof(float) }, nameof(TickPrefix), prefix: true);
            Patch(typeof(PlayerHelper), "SaveCurrentPosition", Type.EmptyTypes, nameof(SavePositionPostfix));
            Patch(typeof(PlayerActivityUI), "CanStartActivity", new[] { typeof(bool), typeof(bool) }, nameof(ActivityPrefix), prefix: true);
            Patch(typeof(TimeMachine), "StartTimeMachine", new[] { typeof(Timestamp), typeof(bool), typeof(string), typeof(bool), typeof(bool) }, nameof(TimeMachinePrefix), prefix: true);
            // Red lights: Gley would move the ride car's target past a red stop line once it is within 5 m.
            Patch(typeof(DrivingAI), "WaypointRequested", new[] { typeof(int), typeof(VehicleTypes) }, nameof(WaypointRequestedPrefix), prefix: true);
            // Gley's "passed" test pops every waypoint behind the car's nose; in a sharp turn that emptied the route.
            Patch(typeof(DrivingAI), "HasReachedOrPassedWaypoint", new[] { typeof(int), typeof(int) }, nameof(PassedPrefix), prefix: true);
            Patch(typeof(UI.Smartphone.FullMenu), "Toggle", new[] { typeof(bool) }, nameof(FullMenuTogglePrefix), prefix: true);
            Patch(typeof(UI.Smartphone.FullMenu), "Toggle", new[] { typeof(bool) }, nameof(FullMenuTogglePostfix));
            Patch(typeof(GameSpeedController), "SetPause", new[] { typeof(bool), typeof(bool) }, nameof(SetPausePrefix), prefix: true);
            Patch(typeof(SfxManager), "SetSoundSnapshotCityMap", new[] { typeof(bool), typeof(float) }, nameof(PhoneSoundPrefix), prefix: true);
            Patch(typeof(RadioPlayer), "OnAccessoryEquipped", new[] { typeof(CargoInstance) }, nameof(RadioAccessoryPrefix), prefix: true);
            Patch(typeof(RadioPlayer), "OnAccessoryUnEquipped", new[] { typeof(CargoInstance) }, nameof(RadioAccessoryPrefix), prefix: true);
            Patch(typeof(TaxiSystem), "TravelTo", new[] { typeof(EntityController) }, nameof(TravelToPrefix), prefix: true);
            Patch(typeof(TrafficManager), "FixedUpdate", Type.EmptyTypes, nameof(TrafficFixedPrefix), prefix: true);
            Patch(typeof(TrafficManager), "FixedUpdate", Type.EmptyTypes, nameof(TrafficFixedPostfix));
            var parkingMovement = Patch(typeof(TrafficManager), "FixedUpdate", Type.EmptyTypes,
                nameof(ParkingTrafficPrefix), prefix: true, finalizer: nameof(ParkingTrafficFinalizer));
            var parkingSpawn = Patch(typeof(PositionValidator), "IsValid", new[] { typeof(UnityEngine.Vector3), typeof(float),
                typeof(float), typeof(float), typeof(bool), typeof(float), typeof(UnityEngine.Quaternion) }, nameof(ParkingSpawnPrefix), prefix: true);
            ParkingTraffic.HooksReady = parkingMovement && parkingSpawn;
            Patch(typeof(TaxiSystem), "GetPrice", new[] { typeof(float) }, nameof(PricePrefix), prefix: true);
            Patch(typeof(CarController), "Update", Type.EmptyTypes, nameof(CarUpdatePostfix));
            Patch(typeof(CarController), "ExitVehicle", Type.EmptyTypes, nameof(ExitPrefix), prefix: true);
            Patch(typeof(UI.ItemPanel.ItemPanelUI), "ClickAutoPark", Type.EmptyTypes, nameof(TeleportPrefix), prefix: true);
            Patch(typeof(Vehicles.SkipBridgeHelper), "SkipBridge", Type.EmptyTypes, nameof(TeleportPrefix), prefix: true);
            Patch(typeof(CarFeatures), "UpdateBridgeHiddenState", Type.EmptyTypes, nameof(BridgeHiddenPrefix), prefix: true);
            Patch(typeof(SmartphonePrivateDriverUI), "OnClickVehicle", new[] { typeof(VehicleInstance) }, nameof(DriverCalledPostfix));
        }

        private static bool RadioAccessoryPrefix(RadioPlayer __instance) => !RideRadio.Owns(__instance);

        private static void TrafficFixedPrefix()
        {
            try { Ride.SteerArcs(); }
            catch (Exception ex) { Log.Error("Arc steering: " + ex.Message); }
        }

        private static void TrafficFixedPostfix()
        {
            try { Ride.TurnAboutMiddle(); }
            catch (Exception ex) { Log.Error("Turning about the middle: " + ex.Message); }
        }

        private static void ParkingTrafficPrefix(TrafficManager __instance, out ParkingTraffic.Frame? __state)
        {
            __state = null;
            if (ParkingTraffic.ActiveCount == 0) return;
            __state = new ParkingTraffic.Frame(__instance);
            ParkingTraffic.BeforeTraffic(__state);
        }

        private static Exception? ParkingTrafficFinalizer(Exception? __exception, ParkingTraffic.Frame? __state)
        {
            __state?.Dispose();
            return __exception;
        }

        private static bool ParkingSpawnPrefix(UnityEngine.Vector3 position, float halfVehicleLength,
            float halfVehicleWidth, float frontWheelOffset, UnityEngine.Quaternion rotation, ref bool __result)
        {
            if (ParkingTraffic.AllowsSpawn(position, halfVehicleLength, halfVehicleWidth, frontWheelOffset, rotation)) return true;
            __result = false;
            return false;
        }

        public static void Remove()
        {
            ParkingTraffic.ReleaseActive();
            ParkingTraffic.HooksReady = false;
            harmony?.UnpatchAll(HarmonyId);
            harmony = null;
        }

        private static bool Patch(Type? type, string method, Type[]? args, string handler, bool prefix = false, string? finalizer = null)
        {
            var name = $"{type?.Name ?? "(type not found)"}.{method}{(args != null && args.Length > 0 ? "(" + string.Join(", ", args.Select(a => a.Name)) + ")" : "")}";
            if (type == null)
            {
                Log.Error($"Patch {name}: Not active, type not found.");
                return false;
            }
            try
            {
                var original = AccessTools.Method(type, method, args);
                if (original == null)
                {
                    Log.Error($"Patch {name}: Not active, method not found.");
                    return false;
                }
                var patch = new HarmonyMethod(typeof(Patches), handler);
                harmony!.Patch(original, prefix: prefix ? patch : null, postfix: prefix ? null : patch,
                    finalizer: finalizer != null ? new HarmonyMethod(typeof(Patches), finalizer) : null);
                Log.Info($"Patch {name}: Active.");
                return true;
            }
            catch (Exception ex)
            {
                Log.Error($"Patch {name}: Not active, {ex.Message}");
                return false;
            }
        }

        private static bool TravelPrefix(TaxiSystem __instance, EntityController target, float minutes, ref IEnumerator __result)
        {
            var ride = Ride.TryCreate(__instance, target, minutes);
            if (ride == null) return true;
            __result = ride;
            return false;
        }

        private static bool DriverUpdatePrefix(PrivateDriverVehicle __instance)
        {
            try { return !Ride.OwnsCarObject(__instance.gameObject); }
            catch { return true; }
        }

        private static bool clockUnread;

        private static void TickPrefix(ref float deltaTimeWithMultiplier)
        {
            try { Ride.CapTick(ref deltaTimeWithMultiplier); }
            catch (Exception ex) { Log.Error("Tick cap: " + ex.Message); }
            if (clockUnread) return;
            try { GameClock.Ticking(deltaTimeWithMultiplier); }
            catch (Exception ex) { clockUnread = true; Log.Error("Clock rate, no longer measured: " + ex); }
        }

        private static void SavePositionPostfix()
        {
            try
            {
                if (!Ride.OwnsPlayer || SaveGameManager.Current == null) return;
                SaveGameManager.Current.LastPlayerPosition = Ride.PickupPosition;
                SaveGameManager.Current.LastPlayerRotation = Ride.PickupRotation;
                Log.Info("Saved during a ride: the save has the pickup point.");
            }
            catch (Exception ex) { Log.Error("Save position: " + ex.Message); }
        }

        private static bool ActivityPrefix(bool showNotification, ref bool __result)
        {
            if (!Ride.OwnsPlayer && !TurnTests.Running) return true;
            if (showNotification) Notice.Text("drivenrides:notice_not_during_ride");
            __result = false;
            return false;
        }

        private static bool PricePrefix(ref float __result)
        {
            if (!(InstanceBehavior<CityManager>.Instance?.cityMap?.Taxi is OwnCarTaxi)) return true;
            __result = 0f;
            return false;
        }

        private static readonly System.Reflection.FieldInfo? BridgesContaining = AccessTools.Field(typeof(CarFeatures), "_bridgesContaining");
        private static readonly System.Collections.Generic.HashSet<int> KeptVisible = new System.Collections.Generic.HashSet<int>();

        private static bool BridgeHiddenPrefix(CarFeatures __instance)
        {
            try
            {
                if (!NwhCar.IsStripped(__instance)) return true;
                if (BridgesContaining?.GetValue(__instance) is System.Collections.Generic.List<Streets.BridgeController> bridges)
                    foreach (var bridge in bridges)
                        if (bridge != null && bridge.IsInCameraBlockMode && KeptVisible.Add(__instance.GetInstanceID()))
                            Log.Trace($"Bridge: kept the ride car visible on '{bridge.name}', hidden from the camera.");
                return false;
            }
            catch { return true; }
        }

        private static bool TeleportPrefix()
        {
            try { return OwnCarDrive.AllowsTeleport(); }
            catch { return true; }
        }

        private static void CarUpdatePostfix(CarController __instance)
        {
            try { OwnCarDrive.AfterCarUpdate(__instance); }
            catch (Exception ex) { Log.Error("Own car, steering assist: " + ex.Message); }
        }

        private static void ExitPrefix(CarController __instance)
        {
            try { OwnCarDrive.BeforeExit(__instance); }
            catch (Exception ex) { Log.Error("Own car, getting out: " + ex.Message); }
        }

        private static bool TravelToPrefix()
        {
            if (!TurnTests.Running) return true;
            Notice.Show("Not while turn tests run.");
            return false;
        }

        private static void TimeMachinePrefix()
        {
            try { Ride.OnTimeMachineStarting(); }
            catch (Exception ex) { Log.Error("Time machine: " + ex.Message); }
        }

        private static bool PassedPrefix(int index, int waypointIndex, ref bool __result)
        {
            try
            {
                var car = Ride.CarCentre(index);
                if (car == null) return true;
                var waypoint = TrafficManager.Instance.GetWaypoint(waypointIndex);
                if (waypoint == null) return true;
                var passed = Ride.HasPassed(index, waypointIndex, waypoint.position, car.Value);
                if (passed == null) return true;
                __result = passed.Value;
                return false;
            }
            catch { return true; }
        }

        private static bool openingPhone;

        private static void FullMenuTogglePrefix(bool show) => openingPhone = show;

        private static readonly System.Reflection.FieldInfo? MixerField = AccessTools.Field(typeof(SfxManager), "audioMixer");

        private static void FullMenuTogglePostfix(bool show)
        {
            openingPhone = false;
            if (!show || !Ride.IsDriving) return;
            try { (MixerField?.GetValue(InstanceBehavior<SfxManager>.Instance) as UnityEngine.Audio.AudioMixer)?.ClearFloat("engine"); }
            catch (Exception ex) { Log.Error("Phone sound: " + ex.Message); }
        }

        private static bool SetPausePrefix(bool newPause)
        {
            if (!openingPhone || !newPause || !Ride.IsDriving) return true;
            Log.Trace("Phone opened during a ride: time goes on.");
            return false;
        }

        private static bool PhoneSoundPrefix(bool onlyUISound) => !(openingPhone && onlyUISound && Ride.IsDriving);

        private static bool WaypointRequestedPrefix(int index)
        {
            try { return !Ride.HoldsAtRed(index); }
            catch { return true; }
        }

        private static void DriverCalledPostfix(VehicleInstance vehicleInstance)
        {
            if (SmartphonePrivateDriverUI.CurrentVehicle != null) DriverShortcut.Remember(vehicleInstance);
        }
    }
}
