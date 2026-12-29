// Ambient light of the cabin: one number, the FLOOD knob 0..1 (0 = off). The knob's default is .55.
float _SSAWarm;
// power of the three hidden lines: ceiling cove, under the glareshield, foot of the consoles. The ceiling fades fastest, so
// that the panel stays readable when the knob is turned down.
float3 AmbientLines(float knob) { return float3(53, 2.1, .12) * pow(max(knob, 1e-4), float3(1.37, 1.0, 1.46)) * step(.001, knob); }
