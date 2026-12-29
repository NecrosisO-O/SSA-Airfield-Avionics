namespace SSAAvionics
{
    public sealed partial class SSAFmc
    {
        private SSAOverheadVesselModule _arrivalStore;
        private int _storedLeg=-1, _storedRevision=-1, _storedVapp=-1;
        private bool _storedActive, _storedManaged;

        partial void BindArrivalStore()
        {
            if (_arrivalStore!=null || Body==null || _state.Vessel.vesselModules==null) return;
            foreach (var module in _state.Vessel.vesselModules)
            {
                if (!(module is SSAOverheadVesselModule store)) continue;
                _arrivalStore=store;
                if (!string.IsNullOrEmpty(store.fmcArrival) && !RestoreArrival(store.fmcArrival))
                    UnityEngine.Debug.LogWarning("[SSAAvionics] Ignored obsolete FMC arrival data.");
                break;
            }
        }

        partial void SyncArrivalStore()
        {
            if (_arrivalStore==null) return;
            var vn=_state.Afds.Vnav;
            bool active=ArrivalActive, managed=vn.ManagedSpeed && !vn.SpeedIntervention;
            if (_storedLeg==ActiveLegIndex && _storedRevision==RouteRevision &&
                _storedVapp==vn.VappIas && _storedActive==active && _storedManaged==managed) return;
            _arrivalStore.fmcArrival=ArrivalSnapshot() ?? "";
            _storedLeg=ActiveLegIndex;
            _storedRevision=RouteRevision;
            _storedVapp=vn.VappIas;
            _storedActive=active;
            _storedManaged=managed;
        }
    }
}
