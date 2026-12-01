#ifndef SIMPLE_VEGETATION_WIND_INCLUDED
#define SIMPLE_VEGETATION_WIND_INCLUDED

// Scene wide wind, written once per frame by an optional GlobalWind driver.
// These live outside the UnityPerMaterial CBUFFER on purpose: globals must stay
// out of it or the SRP Batcher drops the material.
float4 _GlobalWindDirection; // xyz = normalised horizontal direction
float4 _GlobalWindParams;    // x = sway speed, y = gust speed, z = gust amount, w = master strength

// w stays at 0 until something writes the globals. That is the normal state in
// the scene view and in any scene with no driver in it, so the material falls
// back to its own values and a material animates with no setup at all.
bool VegetationWindHasGlobals()
{
    return _GlobalWindParams.w > 0.0;
}

// Everything below works in world space metres, measured from the renderer
// pivot, so the numbers mean the same thing whatever import scale the model
// came in at. _WindStrength 0.06 is six centimetres of tip travel on a mesh
// authored in metres and on one authored in centimetres and scaled up 100x.
//
// positionWS       world space vertex
// direction        normalised horizontal wind direction in world space
// speed            sway frequency
// gustSpeed        frequency of the slow swell layered on top
// gustAmount       how much that swell scales the sway
// master           overall multiplier, 1 when the material drives itself
// strength         metres of travel at full bend
// stiffnessHeight  metres above the pivot where the bend reaches full
// flutter          high frequency per vertex jitter
float3 VegetationWindOffset(float3 positionWS, float3 direction, float speed,
                            float gustSpeed, float gustAmount, float master,
                            float strength, float stiffnessHeight, float flutter)
{
    // Renderer pivot in world space. Taken from the model matrix so every plant
    // gets its own phase and GPU instancing still works.
    float3 pivotWS = float3(UNITY_MATRIX_M._m03, UNITY_MATRIX_M._m13, UNITY_MATRIX_M._m23);
    float3 localWS = positionWS - pivotWS;

    float phase = dot(pivotWS.xz, float2(0.73, 1.31));

    // Pivot sits at the base of the plant, so localWS.y is height above the
    // ground. Squared keeps the trunk still and eases the bend in towards the tips.
    float mask = saturate(localWS.y / max(stiffnessHeight, 0.0001));
    mask *= mask;

    float t = _Time.y * speed + phase;
    float sway = sin(t) + 0.35 * sin(t * 2.37);

    // Slow swell so the wind does not loop visibly.
    float gust = sin(_Time.y * gustSpeed + phase * 0.5) * gustAmount;

    // High frequency, low amplitude, per vertex. Stops the canopy moving as one
    // rigid lump.
    float leaf = sin(t * 4.3 + localWS.x * 11.0 + localWS.z * 8.0) * flutter;

    float amount = (sway * (1.0 + gust) + leaf) * strength * master * mask;
    return direction * amount;
}

#endif
