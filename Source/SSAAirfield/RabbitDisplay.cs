using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;

namespace SSAAirfield
{
    // Frame exposure integrates the original 12ms pulse; physical timing is not widened.
    public sealed class RabbitDisplay : MonoBehaviour
    {
        public double periodSeconds = 0.5;
        public double pulseSeconds = 0.012;
        public int stationsPerEnd = 21;
        public string channelPrefix = "SSAA_Rabbit_";
        readonly List<Binding> bindings = new List<Binding>();
        readonly Stopwatch timer = new Stopwatch();
        double previousTime;
        bool initialized;

        sealed class Binding
        {
            public Renderer renderer;
            public int materialIndex, colorProperty, station;
            public Color color;
            public MaterialPropertyBlock block;
        }

        public int Initialize()
        {
            if (initialized) return bindings.Count;
            foreach (var channel in GetComponentsInChildren<Transform>(true))
            {
                if (!channel.name.StartsWith(channelPrefix, StringComparison.Ordinal)) continue;
                int station;
                if (!Int32.TryParse(channel.name.Substring(channel.name.LastIndexOf('_')+1), out station) || station < 0 || station >= stationsPerEnd)
                    continue;
                foreach (var renderer in channel.GetComponentsInChildren<Renderer>(true))
                {
                    var materials = renderer.sharedMaterials;
                    for (int i = 0; i < materials.Length; i++)
                    {
                        var material = materials[i];
                        string property = material.HasProperty("_TintColor") ? "_TintColor" : material.HasProperty("_EmissiveColor") ? "_EmissiveColor" : null;
                        if (property == null) continue;
                        var color = material.GetColor(property);
                        if (color.a <= 0) continue;
                        bindings.Add(new Binding { renderer=renderer, materialIndex=i, colorProperty=Shader.PropertyToID(property), station=station, color=color, block=new MaterialPropertyBlock() });
                    }
                }
            }
            initialized = true; timer.Start(); previousTime = 0;
            return bindings.Count;
        }

        public void RenderInterval(double start, double end)
        {
            if (!initialized) Initialize();
            foreach (var binding in bindings)
            {
                float exposure = (float)SignalTiming.Coverage(start, end, binding.station * periodSeconds/stationsPerEnd, periodSeconds, pulseSeconds);
                Color color = binding.color;
                color.r *= exposure; color.g *= exposure; color.b *= exposure;
                binding.renderer.GetPropertyBlock(binding.block, binding.materialIndex);
                binding.block.SetColor(binding.colorProperty, color);
                binding.renderer.SetPropertyBlock(binding.block, binding.materialIndex);
            }
        }

        void Start() { Initialize(); }
        void LateUpdate()
        {
            double now = timer.Elapsed.TotalSeconds;
            // Long loading stalls are not a camera exposure; avoid illuminating the entire sequence.
            RenderInterval(Math.Max(previousTime, now - 0.1), now);
            previousTime = now;
        }
    }
}
