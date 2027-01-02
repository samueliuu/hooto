cbuffer Params : register(b0) {
    float4 c0, c1, c2, c3, c4, c5, c6, c7, c8, c9, c10, c11, c12;
};
#define uViewport c0.xy
#define uHaloWidth c0.z
#define uHaloBlur c0.w
#define uHaloRadius c1.x
#define uHaloFade c1.y
#define uHaloFlow c1.z
#define uCoreWidth c1.w
#define uCoreBlur c2.x
#define uCoreRadius c2.y
#define uCoreFade c2.z
#define uCoreFlow c2.w
#define uHaloTint c3
#define uCoreTint c4
#define uWaveOrigin c5
#define uWaveShape c6
#define uWaveNear c7
#define uWaveMid c8
#define uWaveFar c9
#define uWaveAxis c10
#define uEdgeBoost c11.x
#define uVeil c11.y
#define uTopDepth c11.z
#define uSettle c12

float ss(float e0, float e1, float x) {
    float t = clamp((x - e0) / (e1 - e0), 0.0, 1.0);
    return t * t * (3.0 - 2.0 * t);
}

float grain(float2 p) {
    float2 q = frac(p * float2(0.3183099, 0.3678794)) + 0.1;
    q = q + dot(q, q + 19.19);
    return frac(q.x * q.y);
}

float square(float x) { return x * x; }

float veilLevel(float fromBottom) {
    if (fromBottom < 0.18) {
        return lerp(0.3, 0.195, fromBottom / 0.18);
    }
    if (fromBottom < 0.36) {
        return lerp(0.195, 0.0825, (fromBottom - 0.18) / 0.18);
    }
    if (fromBottom < 0.48) {
        return lerp(0.0825, 0.0225, (fromBottom - 0.36) / 0.12);
    }
    return lerp(0.0225, 0.0, clamp((fromBottom - 0.48) / 0.08, 0.0, 1.0));
}

float ringDistance(float2 pIn, float radius) {
    float r = max(radius, 0.0);
    float2 halfView = uViewport * 0.5;
    float2 p = abs(pIn - halfView) - (halfView - float2(r, r));
    float outside = length(max(p, float2(0.0, 0.0)));
    float inside = min(max(p.x, p.y), 0.0);
    return -(outside + inside - r);
}

float4 tintRamp(float tIn, float3 tint) {
    float t = frac(tIn);
    float4 end = float4(tint, 0.8);
    float4 mid = float4(tint, 0.0);
    float4 lo = lerp(end, mid, ss(0.0, 0.5, t));
    float4 hi = lerp(mid, end, ss(0.5, 1.0, t));
    return t < 0.5 ? lo : hi;
}

float crispRing(float2 p, float width, float radius) {
    float d = ringDistance(p, radius);
    float halfW = max(width * 0.5, 1.0);
    return ss(halfW, 0.0, abs(d));
}

float tiltedRing(float2 pixel, float width, float radius, float blur, float cosA, float sinA, float2 offset) {
    float2 rotated = float2(offset.x * cosA - offset.y * sinA, offset.x * sinA + offset.y * cosA);
    return crispRing(pixel + rotated * blur, width, radius);
}

float featheredRing(float2 pixel, float width, float radius, float blurIn, float cosA, float sinA) {
    float blur = max(blurIn, 0.5);
    float sum = crispRing(pixel, width, radius) * 1.00000000;
    sum += tiltedRing(pixel, width, radius, blur, cosA, sinA, float2(0.5253, -0.1547)) * 0.54895195;
    sum += tiltedRing(pixel, width, radius, blur, cosA, sinA, float2(-0.4254, -0.3611)) * 0.53648497;
    sum += tiltedRing(pixel, width, radius, blur, cosA, sinA, float2(0.0840, 0.6276)) * 0.44848703;
    sum += tiltedRing(pixel, width, radius, blur, cosA, sinA, float2(-0.6783, 0.2515)) * 0.35109927;
    sum += tiltedRing(pixel, width, radius, blur, cosA, sinA, float2(-0.2049, -0.8231)) * 0.23717542;
    sum += tiltedRing(pixel, width, radius, blur, cosA, sinA, float2(0.7975, 0.4521)) * 0.18622469;
    sum += tiltedRing(pixel, width, radius, blur, cosA, sinA, float2(-0.8654, -0.1832)) * 0.20909663;
    sum += tiltedRing(pixel, width, radius, blur, cosA, sinA, float2(0.1521, -0.5736)) * 0.49445322;
    sum += tiltedRing(pixel, width, radius, blur, cosA, sinA, float2(0.5612, 0.2138)) * 0.48611417;
    sum += tiltedRing(pixel, width, radius, blur, cosA, sinA, float2(-0.1834, 0.3015)) * 0.77952102;
    sum += tiltedRing(pixel, width, radius, blur, cosA, sinA, float2(-0.4421, 0.7531)) * 0.21757231;
    sum += tiltedRing(pixel, width, radius, blur, cosA, sinA, float2(0.8123, -0.4986)) * 0.16253425;
    sum += tiltedRing(pixel, width, radius, blur, cosA, sinA, float2(-0.7211, -0.6173)) * 0.16495394;
    sum += tiltedRing(pixel, width, radius, blur, cosA, sinA, float2(0.2412, -0.9012)) * 0.17540148;
    return sum / 6.22071317;
}

float4 lightLayer(float2 pixPos, float mask, float lit, float fade, float flow, float3 tint) {
    float4 ramp = tintRamp((pixPos.y + flow) / max(uViewport.y, 1.0), tint);
    float alpha = min(mask * clamp(fade, 0.0, 1.0) * lit * ramp.a, 1.0);
    return float4(ramp.rgb * alpha, alpha);
}

struct VsOut { float4 pos : SV_Position; };

VsOut VSMain(uint vid : SV_VertexID) {
    VsOut o;
    o.pos = float4(vid == 0 ? -1.0 : (vid == 1 ? -1.0 : 3.0), vid == 0 ? -1.0 : (vid == 1 ? 3.0 : -1.0), 0.0, 1.0);
    return o;
}

float4 PSMain(VsOut input) : SV_Target {
    float2 pixel = input.pos.xy;
    float angle = grain(pixel) * 6.2831853;
    float cosA = cos(angle);
    float sinA = sin(angle);
    float haloMask = featheredRing(pixel, uHaloWidth, uHaloRadius, uHaloBlur, cosA, sinA);
    float coreMask = featheredRing(pixel, uCoreWidth, uCoreRadius, uCoreBlur, cosA, sinA);

    float reveal = 1.0;
    float4 band = float4(0.0, 0.0, 0.0, 0.0);
    if (uWaveAxis.w > 0.5) {
        float2 q = pixel - uWaveOrigin.xy;
        float2 v = float2(max(abs(q.x * uWaveAxis.x) - uWaveAxis.y, 0.0), q.y);
        float l = max(length(v), 0.001);
        float2 grad = float2(v.x * sign(q.x) * uWaveAxis.x, v.y) / l;
        float g = max(length(grad), 0.001);
        float along = q.x * uWaveAxis.z;
        float wt = uWaveShape.w;
        float bend = 0.6 * sin(along * 0.0062 + wt * 1.3) +
                     0.4 * sin(along * 0.0131 - wt * 1.7 + 1.9);
        float d = (l - uWaveOrigin.z) / g + uWaveShape.z * bend;
        float lead = max(uWaveShape.x, 1.0);
        float tail = max(uWaveShape.y, 1.0);

        reveal = 1.0 - ss(-lead * 0.7, lead * 0.5, d);

        if (uWaveOrigin.w > 0.001 && d < lead) {
            float lobes = 0.5 + 0.5 * sin(along * 0.0088 + wt * 1.5) *
                                cos(along * 0.0041 - wt * 0.8 + 1.1);
            float a;
            if (d >= 0.0) {
                float k = 1.0 - d / lead;
                a = k * k * k * (k * (k * 6.0 - 15.0) + 10.0);
            } else {
                float tt = clamp(-d / (tail * lerp(0.55, 1.25, lobes)), 0.0, 1.0);
                a = pow(1.0 - tt, 2.2);
            }
            a = a * uWaveOrigin.w * lerp(0.55, 1.0, haloMask);

            float dc = d * uWaveAxis.z;
            float tailDips = tail * uWaveAxis.z;
            float w1 = 0.5 + 0.5 * sin(along * 0.0047 + wt * 0.8 + dc * 0.006);
            float3 col = lerp(uWaveNear.rgb, uWaveMid.rgb, w1);
            col = lerp(col, uWaveFar.rgb, 0.8 * clamp(-dc / (tailDips * 0.7), 0.0, 1.0));
            col = lerp(col, lerp(uWaveMid.rgb, float3(1.0, 1.0, 1.0), 0.45),
                       0.4 * exp(-square((dc - 20.0) / 36.0)));
            col = lerp(col, float3(1.0, 1.0, 1.0), 0.55 * exp(-square((dc + 8.0) / 17.0)));
            band = float4(col * a, a);
        }
    }

    float lit = reveal * uEdgeBoost;
    float4 halo = lightLayer(pixel, haloMask, lit, uHaloFade, uHaloFlow, uHaloTint.rgb);
    float4 core = lightLayer(pixel, coreMask, lit, uCoreFade, uCoreFlow, uCoreTint.rgb);
    float4 glow = core + halo * (1.0 - core.a);
    float veil = veilLevel(1.0 - pixel.y / uViewport.y) * clamp(uVeil, 0.0, 1.0);
    glow = glow + float4(0.0, 0.0, 0.0, veil) * (1.0 - glow.a);
    float4 wave = band + glow * (1.0 - band.a);

    float2 pos = pixel / uViewport;
    float edgeX = abs(2.0 * pos.x - 1.0);
    float pixelY = pixel.y;
    float settleMix = ss(0.0, 1.0, uSettle.x * 1.55 - 0.55 * (1.0 - pos.y));
    float spread = lerp(1.6, 0.202, uSettle.y);
    float taper = 1.0 - ss(spread * 0.42, spread, edgeX);
    float top = 1.0 - ss(0.0, uTopDepth, pixelY);
    float lampAlpha = top * taper * 0.56;
    float4 lamp = float4(uCoreTint.rgb * lampAlpha, lampAlpha);
    float4 result = lerp(wave, lamp, settleMix);
    return result * (1.0 - uSettle.z) * uSettle.w;
}
