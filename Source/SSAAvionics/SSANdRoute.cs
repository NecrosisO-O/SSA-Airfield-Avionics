using System;
using System.Collections.Generic;

namespace SSAAvionics
{
    // Resolve FMC occurrences into the map arrays, independently of the camera and KSP scene.
    internal static class SSANdRoute
    {
        private static int RunwayIndex(string name)
        {
            if (name == null) return -1;
            RunwaySpec[] r = SSARunwayGuidance.Runways;
            for (int i = 0; i < r.Length; i++)
                if (r[i].ShortId == name) return i;
            return -1;
        }

        internal static SSANdRunway RunwayGeometry(int i)
        {
            RunwaySpec[] r = SSARunwayGuidance.Runways;
            RunwaySpec thr = r[i ^ 1], end = r[i];        // each localizer antenna sits beyond the far end of its runway
            return new SSANdRunway { Name = end.ShortId, ThrLat = thr.LocLat, ThrLon = thr.LocLon, EndLat = end.LocLat, EndLon = end.LocLon,
                HalfWidthKm = i < 2 ? 0.060 : 0.034 };
        }

        private static bool SameBody(SSAFmcFix f, string body) =>
            f != null && string.Equals(f.BodyName, body, StringComparison.OrdinalIgnoreCase);

        private static SSANdFix ToFix(SSAFmcFix f) => new SSANdFix
        {
            Name = f.Name, ShapeOnly = f.ShapeOnly, Lat = f.Latitude, Lon = f.Longitude, Runway = f.Runway != null && f.Name == f.Runway.ShortId,
            AltConstraint = f.HasAltitudeConstraint ? f.AltitudeConstraintM : double.NaN, Ete = double.NaN
        };

        internal static void Fill(SSAFmc fmc, SSANdNavInput n, string body, int step)
        {
            IReadOnlyList<SSAFmcFix> fixes = fmc.ActiveFixes;
            int act = fmc.ActiveLegIndex;
            SSAFmcFix origin = fmc.RouteOrigin, dest = fmc.RouteDestination;
            int active = -1;
            if (SameBody(fmc.ActiveFrom, body)) n.Route[n.RouteCount++] = ToFix(fmc.ActiveFrom);
            int pln = fmc.PlanStepModified ? -1 : step;
            for (int i = act; i < fixes.Count && n.RouteCount < n.Route.Length - 1; i++)
            {
                if (!SameBody(fixes[i], body)) continue;
                if (i == act) active = n.RouteCount;
                if (i == pln) n.PlnCentre = n.RouteCount;
                n.Route[n.RouteCount++] = ToFix(fixes[i]);
            }
            if (SameBody(dest, body))
            {
                if (fixes.Count == 0 || fixes[fixes.Count - 1].Name != dest.Name)
                    n.Route[n.RouteCount++] = ToFix(dest);
                if (active < 0 && act == fixes.Count) active = n.RouteCount - 1;
                if (pln == fixes.Count) n.PlnCentre = n.RouteCount - 1;
            }
            if (active < 0 || active >= n.RouteCount)
            {
                n.RouteCount = 0;
            }
            else
            {
                n.Active = active;
                n.From = active - 1;
                n.ActiveName = n.Route[active].Name;
                double d = fmc.ActiveTrackKm;
                n.JoinCount=Math.Min(fmc.JoinCount,n.Join.Length);
                for(int j=0;j<n.JoinCount;j++) n.Join[j]=ToFix(fmc.JoinPoint(j));
                if (n.Route[active].ShapeOnly)
                {
                    n.ActiveName = "ARC";
                    for (int j=active+1;j<n.RouteCount;j++)
                    {
                        d+=SSANdPlot.DistanceKm(n.Route[j-1].Lat,n.Route[j-1].Lon,n.Route[j].Lat,n.Route[j].Lon,n.BodyKm);
                        if (!n.Route[j].ShapeOnly) { n.ActiveName=n.Route[j].Name; break; }
                    }
                }
                n.ActiveKm = d;
                if (n.Gs > 1)
                {
                    n.ActiveEte = d * 1000 / n.Gs;
                    double cum = fmc.ActiveTrackKm;
                    n.Route[active].Ete = cum*1000/n.Gs;
                    for (int i = active + 1; i < n.RouteCount; i++)
                    {
                        cum += SSANdPlot.DistanceKm(n.Route[i - 1].Lat, n.Route[i - 1].Lon, n.Route[i].Lat, n.Route[i].Lon, n.BodyKm);
                        n.Route[i].Ete = cum * 1000 / n.Gs;
                    }
                }
                if (n.From >= 0)
                {
                    // cross-track (+ right) of the aircraft from the active leg (great circle from -> active)
                    SSANdFix a = n.Route[n.From], b = n.Route[active];
                    double d13 = SSANdPlot.DistanceKm(a.Lat, a.Lon, n.Lat, n.Lon, n.BodyKm) / n.BodyKm;
                    double t13 = SSANdPlot.Bearing(a.Lat, a.Lon, n.Lat, n.Lon) * Math.PI / 180, t12 = SSANdPlot.Bearing(a.Lat, a.Lon, b.Lat, b.Lon) * Math.PI / 180;
                    n.XtkKm = Math.Asin(Math.Sin(d13) * Math.Sin(t13 - t12)) * n.BodyKm;
                }
                if (fmc.TurnActive || fmc.JoinCount>0) n.XtkKm=fmc.LateralKm;
                PlaceDescent(n,fmc.DescentKm);
                // TRAJ reference: FMC destination runway threshold (runway course), else the active waypoint (leg course)
                int rw = dest != null && SameBody(dest, body) ? RunwayIndex(dest.Name) : -1;
                if (rw >= 0)
                {
                    SSANdRunway g = RunwayGeometry(rw);
                    n.TrajRefValid = true;
                    n.TrajRefLat = g.ThrLat;
                    n.TrajRefLon = g.ThrLon;
                    n.TrajRefCourse = SSARunwayGuidance.Runways[rw].HeadingDeg;
                }
                else
                {
                    n.TrajRefValid = true;
                    n.TrajRefLat = n.Route[active].Lat;
                    n.TrajRefLon = n.Route[active].Lon;
                    n.TrajRefCourse = n.From >= 0 ? SSANdPlot.Bearing(n.Route[n.From].Lat, n.Route[n.From].Lon, n.TrajRefLat, n.TrajRefLon)
                        : SSANdPlot.Bearing(n.Lat, n.Lon, n.TrajRefLat, n.TrajRefLon);
                }
            }
            // FMC origin / destination runway outlines
            int oi = origin != null && SameBody(origin, body) ? RunwayIndex(origin.Name) : -1;
            int di = dest != null && SameBody(dest, body) ? RunwayIndex(dest.Name) : -1;
            if (oi >= 0) n.Runways[n.RunwayCount++] = RunwayGeometry(oi);
            if (di >= 0 && di != oi) n.Runways[n.RunwayCount++] = RunwayGeometry(di);
            // A modified route can have a different number of fixes. Resolve STEP in its own array,
            // including the leg origin at index 0 and the destination outside the FMC fixes list.
            IReadOnlyList<SSAFmcFix> mod = fmc.ModifiedFixes;
            if (fmc.Modified && mod != null)
            {
                int first = fmc.PreviewLegIndex;
                if (first < 0 || first > mod.Count) return;
                SSAFmcFix start = fmc.PreviewFrom;
                if (start != null && !SameBody(start, body)) return;
                n.Mod[n.ModCount++] = start != null ? ToFix(start) :
                    new SSANdFix { Lat = n.Lat, Lon = n.Lon, Runway = true, AltConstraint = double.NaN, Ete = double.NaN };
                int selected = fmc.PlanStepModified ? step : -1;
                for (int i = first; i < mod.Count && n.ModCount < n.Mod.Length - 1; i++)
                {
                    if (!SameBody(mod[i], body)) continue;
                    if (selected == i) n.ModCentre = n.ModCount;
                    n.Mod[n.ModCount++] = ToFix(mod[i]);
                }
                SSAFmcFix md = fmc.ModifiedDestination;
                if (SameBody(md, body))
                {
                    if (mod.Count == 0 || mod[mod.Count - 1].Name != md.Name)
                        n.Mod[n.ModCount++] = ToFix(md);
                    if (selected == mod.Count) n.ModCentre = n.ModCount - 1;
                }
            }
        }

        // March along the displayed ACT geometry. T/D never changes the leg sequence.
        private static void PlaceDescent(SSANdNavInput n,double remaining)
        {
            n.HasDescent=false;
            if (!(remaining>0) || double.IsInfinity(remaining)) return;
            double lat=n.Lat,lon=n.Lon;
            for (int i=0;i<n.JoinCount+n.RouteCount-n.Active;i++)
            {
                SSANdFix point=i<n.JoinCount?n.Join[i]:n.Route[n.Active+i-n.JoinCount];
                double km=SSANdPlot.DistanceKm(lat,lon,point.Lat,point.Lon,n.BodyKm);
                if (km>=remaining)
                {
                    SSANdPlot.Destination(lat,lon,SSANdPlot.Bearing(lat,lon,point.Lat,point.Lon),remaining,n.BodyKm,
                        out n.DescentLat,out n.DescentLon);
                    n.HasDescent=true;
                    break;
                }
                remaining-=km; lat=point.Lat; lon=point.Lon;
            }
        }
    }
}
