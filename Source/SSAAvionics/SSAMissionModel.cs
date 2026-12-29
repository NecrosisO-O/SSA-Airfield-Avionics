using System;
using System.Collections.Generic;
using UnityEngine;

namespace SSAAvionics
{
    // Display data only. No vessel, part, MAS or TAC types in this file or the renderer.
    internal struct SSAMissionConic
    {
        // Projected unit vectors toward periapsis and 90 degrees beyond it.
        internal Vector2 P, Q;
        internal double LatusKm, E, Anomaly, LimitKm;
        internal bool Valid => LatusKm > 0;
        internal double Radius(double angle) => LatusKm / (1 + E * Math.Cos(angle));
        internal Vector2 Position(double angle) =>
            (P * (float)Math.Cos(angle) + Q * (float)Math.Sin(angle)) * (float)Radius(angle);
    }

    internal struct SSAMissionOrbit
    {
        internal string Body, Situation, Target, NextBody;
        internal bool Flying, Sas, Node, Impact, Trajectories;
        internal int SasMode, NodeCount;
        internal double RadiusKm, AtmKm, AltKm, Speed, Ap, Pe, ToAp, ToPe, Period, Inclination, Eccentricity;
        internal double Available, Dv, NodeIn, Burn, Radial, Normal, Prograde, NewAp, NewPe;
        internal double Distance, RelativeSpeed, Closing, Lat, Lon, ToImpact;
        internal SSAMissionConic Orbit, Planned;
        internal Vector2? NodeKm;
    }

    internal struct SSAMissionDock
    {
        internal string Reference, Target, Camera, Ship;
        internal int CameraCount, Index;
        internal bool Overlay, Power, HasPort, Control, HasTarget, TargetPort, Rcs, Precision, Bay, Lights;
        internal double X, Y, Z, Vx, Vy, Vz, Pitch, Yaw, Roll;
    }

    internal enum SSAMissionDevice { Absent, Off, On, Fault, Unknown }

    internal struct SSAMissionSystems
    {
        internal SSAEicasModel Eicas;
        internal string Vessel;
        internal double Ec, Capacity, Thrust, Dv, Signal;
        internal bool Comm, Home, Connected, Bus, Brakes, Bridge, Test, Rcs, Sas;
        internal SSAMissionDevice Solar, Cells, Apu, Battery, Radiator, Cooling, Bay, Antenna, Gimbal, Tx;
    }

    internal struct SSAMissionResource
    {
        internal double Amount, Capacity;
        // Positive means tank level is rising, including waste production.
        internal double Net, Nominal;
        internal double Fraction => Capacity > 0 ? Amount / Capacity : double.NaN;
    }

    internal sealed class SSAMissionLife
    {
        internal const int Rows = 7, CrewPerPage = 4;
        internal static readonly string[] Labels = { "FOOD", "WATER", "OXYGEN", "ELEC", "CO2", "WASTE H2O", "WASTE" };
        internal readonly SSAMissionResource[] Stores = new SSAMissionResource[Rows];
        internal readonly List<string> Crew = new List<string>();
        internal int Seats, CrewPage;
        internal int Pages => Math.Max(1, (Crew.Count + CrewPerPage - 1) / CrewPerPage);
        internal bool Tac, TacKnown, TacEnabled, HasPlan, Plan, Hourly, Hours;
        internal double DaySeconds = 21600;
        internal int Scrub, ScrubOn, Reclaim, ReclaimOn, Oxygen, OxygenOn;
        internal double Rate(int index) => Plan ? Stores[index].Nominal : Stores[index].Net;
        internal double TimeLeft(int index)
        {
            var r = Stores[index];
            if (r.Capacity <= 0) return double.NaN;
            double quantity = index < 4 ? r.Amount : r.Capacity - r.Amount;
            if (quantity <= 0) return 0;
            double rate = index < 4 ? -Rate(index) : Rate(index);
            if (double.IsNaN(rate)) return double.NaN;
            return rate > 1e-12 ? quantity / rate : double.PositiveInfinity;
        }

        // Waste filling is reported separately. A full waste tank is not a crew endurance prediction.
        internal int Limit(bool waste)
        {
            int result = -1;
            double shortest = double.PositiveInfinity;
            for (int i = waste ? 4 : 0; i < (waste ? Rows : 4); ++i)
            {
                double t = TimeLeft(i);
                if (t < shortest) { shortest = t; result = i; }
            }
            return result;
        }
    }
}
