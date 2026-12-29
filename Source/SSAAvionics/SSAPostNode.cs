using System.Collections;
using UnityEngine;

namespace SSAAvionics
{
    public sealed partial class SSAMasProxy
    {
        private enum NodeLamp { Dark, Ready, Running, Inhibit }
        private const float NodeHoldSeconds = .8f;
        private int _nodePress, _lightFrame = -1;
        private ManeuverNode _heldNode;
        private Vector3d _heldDv;
        private double _heldUt;
        private float _pressedAt;
        private Color32 _nodeColor;

        private NodeLamp NodeState(out string reason)
        {
            reason = "MJ UNAVAILABLE";
            if (V == null || V != FlightGlobals.ActiveVessel || !_s.Ovh.PoweredBus) return NodeLamp.Dark;
            var mj = _s.Efb.MechJeb;
            if (!mj.NodeStatus(out bool running, out bool busy)) return NodeLamp.Dark;
            // Abort stays available through the end of a burn, even if the node was removed.
            if (running) return NodeLamp.Running;
            if (!mj.HasNode) { reason = "NO NODE"; return NodeLamp.Dark; }
            if (_s.Afds.ApDisengagedBar) reason = "RESET AP DISC";
            else if (_s.Entry.Active) reason = "ENTRY ACTIVE";
            else if (_s.Efb.McpEngaged || _s.Afds.CmdA) reason = "MCP ACTIVE";
            else if (busy) reason = "MJ BUSY";
            else if (!V.IsControllable) reason = "NO CONTROL";
            else { reason = ""; return NodeLamp.Ready; }
            return NodeLamp.Inhibit;
        }

        // MAS requests the three colour channels separately. Sample the executor once per frame.
        public double PostNodeLight(double channel)
        {
            if (_lightFrame != Time.frameCount)
            {
                _lightFrame = Time.frameCount;
                var lamp = NodeState(out _);
                _nodeColor = !_s.Ovh.PoweredBus ? default :
                    _s.LampTestActive ? new Color32(255, 255, 255, 255) :
                    lamp == NodeLamp.Running ? new Color32(45, 246, 103, 255) :
                    lamp == NodeLamp.Inhibit ? new Color32(255, 155, 25, 255) :
                    lamp == NodeLamp.Ready ? new Color32(225, 240, 255, 255) : default;
            }
            return channel == 0 ? _nodeColor.r : channel == 1 ? _nodeColor.g : _nodeColor.b;
        }

        private void CancelNodeHold()
        {
            ++_nodePress;
            _heldNode = null;
            _lightFrame = -1;
        }

        private static void NodeNotice(string text) =>
            ScreenMessages.PostScreenMessage(text, 2f, ScreenMessageStyle.UPPER_CENTER);

        public double PostNodeKey(double down)
        {
            if (down <= 0)
            {
                // A release can fall between frames at the threshold. It can never abort.
                if (_heldNode != null) AdvanceNodeHold();
                CancelNodeHold();
                return 0;
            }
            CancelNodeHold();
            if (FlightDriver.Pause || !_s.Ovh.PoweredBus) return 0;
            var status = NodeState(out string reason);
            if (status == NodeLamp.Running)
            {
                NodeNotice(_s.Efb.MechJeb.CommandNode(null, true) ? "MJ NODE ABORTED" : "MJ ABORT FAILED");
                return 1;
            }
            if (status != NodeLamp.Ready) { NodeNotice(reason); return 0; }
            _heldNode = _s.Efb.MechJeb.NextNode;
            _heldUt = _heldNode.UT;
            _heldDv = _heldNode.DeltaV;
            _pressedAt = Time.realtimeSinceStartup;
            _fc.StartCoroutine(WatchNodeKey(_nodePress));
            return 1;
        }

        // A mouse press is measured in real seconds, independently of physics warp.
        private IEnumerator WatchNodeKey(int press)
        {
            while (press == _nodePress && _heldNode != null)
            {
                yield return null;
                if (press != _nodePress) yield break;
                if (!Input.GetMouseButton(0)) CancelNodeHold();
                else AdvanceNodeHold();
            }
        }

        private void AdvanceNodeHold()
        {
            if (FlightDriver.Pause || !Application.isFocused || !HighLogic.LoadedSceneIsFlight ||
                CameraManager.Instance == null || CameraManager.Instance.currentCameraMode != CameraManager.CameraMode.IVA ||
                V == null || V != FlightGlobals.ActiveVessel || _fc.vessel != V)
            {
                CancelNodeHold();
                return;
            }
            NodeLamp status = NodeState(out string reason);
            if (status != NodeLamp.Ready || _s.Efb.MechJeb.NextNode != _heldNode ||
                _heldNode.UT != _heldUt || (_heldNode.DeltaV - _heldDv).sqrMagnitude > 1e-12)
            {
                CancelNodeHold();
                if (status == NodeLamp.Ready) reason = "MJ NODE CHANGED";
                if (status == NodeLamp.Running) reason = "MJ NODE ACTIVE";
                NodeNotice(reason + " / HOLD CANCELLED");
                return;
            }
            if (Time.realtimeSinceStartup - _pressedAt < NodeHoldSeconds) return;
            ManeuverNode target = _heldNode;
            CancelNodeHold();
            if (!_s.Efb.MechJeb.CommandNode(target, false)) NodeNotice("MJ NODE UNAVAILABLE");
        }
    }
}
