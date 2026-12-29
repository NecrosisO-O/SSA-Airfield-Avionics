using System;
using System.Globalization;
using KerbalKonstructs.Core;
using UnityEngine;

namespace SSAAirfield
{
    public sealed class AirfieldLights : StaticModule
    {
        public string pulseSeconds = "0.012";

        void Start()
        {
            if (!gameObject.GetComponent<DirectionalFaces>()) gameObject.AddComponent<DirectionalFaces>();
            var display = gameObject.GetComponent<RabbitDisplay>();
            if (display == null) display = gameObject.AddComponent<RabbitDisplay>();
            double pulse;
            if (Double.TryParse(pulseSeconds, NumberStyles.Float, CultureInfo.InvariantCulture, out pulse) && pulse > 0 && pulse < 0.5 / 21)
                display.pulseSeconds = pulse;
            int count = display.Initialize();
            Debug.Log("[SSAAirfield] Rabbit display initialized: " + count + " emission bindings, 2Hz, " + display.pulseSeconds + "s pulse.");
        }
    }
}
