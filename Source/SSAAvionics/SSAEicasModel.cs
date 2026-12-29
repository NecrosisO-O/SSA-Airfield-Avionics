namespace SSAAvionics
{
    internal enum SSACasLevel { Memo, Advisory, Caution, Warning }

    internal struct SSACasMessage
    {
        internal SSACasLevel Level;
        internal string Text;

        internal SSACasMessage(SSACasLevel level, string text)
        {
            Level = level;
            Text = text;
        }
    }

    internal struct SSAEngineIndication
    {
        internal string Name, Type, Mode;
        internal float Thrust, Command, Limit, Temp, Flow, Isp;
        internal int Count;
        internal bool Active, HasFlow, HasIsp, Fail, Selected;   // Selected = rocket group selected on the ROCKET ENG panel
    }

    internal struct SSAFuelIndication
    {
        internal string Name;
        internal double Tonnes, Capacity, Units, Rate, Locked, Demand;
    }

    internal struct SSAEicasModel
    {
        internal string ThrustMode, Hottest;
        internal float Limit, Twr, Sat, Skin, InternalHeat;
        internal bool Vacuum, CanToggleEngines, CanToggleMode, AirAvailable, AirModeAvailable, HasAirSystem;
        // Engines[0..2] = engine groups 1 / 2 / 3 (left / centre / right, same split as the cutoff levers).
        // An empty group has Count == 0 and is not drawn. Lever groups hold air-breathing + multimode engines;
        // pure rockets are in Rockets[0..2] (same L / C / R split) unless the vessel has no lever engines at all,
        // in which case DialRockets is set and the rockets are shown on the dials instead.
        internal SSAEngineIndication[] Engines, Rockets;
        internal bool DialRockets, RocketArm;
        internal int EngineCount, EngineOverflow, FuelCount, FuelOffset, CasCount, CasOffset, Flaps;
        internal SSAFuelIndication[] Fuel;
        internal SSACasMessage[] Cas;
        internal double FuelTotal, Endurance, Electric, ElectricRate;
        internal bool ElectricRateCaution;
        internal float Air, AirTrend;
        internal SSAGearState Gear;
    }
}

