#version 100
precision mediump float;

// hooto entrance glow, drawn on a reduced offscreen surface and composited
// over the desktop. Lengths are in this surface's pixels.
uniform vec2 uViewport;

// Two soft frames around the screen edge: a wide halo and a tighter core.
uniform float uHaloWidth;
uniform float uHaloBlur;
uniform float uHaloRadius;
uniform float uHaloFade;
uniform vec4 uHaloTint;
uniform float uHaloFlow;
uniform float uCoreWidth;
uniform float uCoreBlur;
uniform float uCoreRadius;
uniform float uCoreFade;
uniform vec4 uCoreTint;
uniform float uCoreFlow;

// Entry wave: uWaveOrigin is x, y start point, radius, intensity.
uniform vec4 uWaveOrigin;
// uWaveShape is leading feather, trailing length, bend, elapsed seconds.
uniform vec4 uWaveShape;
uniform vec4 uWaveNear;
uniform vec4 uWaveMid;
uniform vec4 uWaveFar;
// uWaveAxis is squash, half straight span, dips per pixel, playing flag.
uniform vec4 uWaveAxis;
// Brightness right after the wavefront has passed.
uniform float uEdgeBoost;
// How strongly the bottom of the screen is darkened.
uniform float uVeil;
// uSettle is settle progress, lamp handoff, lamp amount, overall opacity.
uniform vec4 uSettle;
uniform float uTopDepth;

float grain(vec2 p) {
  vec2 q = fract(p * vec2(0.3183099, 0.3678794)) + 0.1;
  q = q + dot(q, q + 19.19);
  return fract(q.x * q.y);
}

float square(float x) {
  return x * x;
}

// Darkening under the glow: densest at the bottom edge, gone above 56% height.
float veilLevel(float fromBottom) {
  if (fromBottom < 0.18) {
    return mix(0.3, 0.195, fromBottom / 0.18);
  }
  if (fromBottom < 0.36) {
    return mix(0.195, 0.0825, (fromBottom - 0.18) / 0.18);
  }
  if (fromBottom < 0.48) {
    return mix(0.0825, 0.0225, (fromBottom - 0.36) / 0.12);
  }
  return mix(0.0225, 0.0, clamp((fromBottom - 0.48) / 0.08, 0.0, 1.0));
}

float ringDistance(vec2 pIn, float radius) {
  float r = max(radius, 0.0);
  vec2 halfView = uViewport * 0.5;
  vec2 p = abs(pIn - halfView) - (halfView - vec2(r));
  float outside = length(max(p, vec2(0.0)));
  float inside = min(max(p.x, p.y), 0.0);
  return -(outside + inside - r);
}

// Looping gradient: tint at both ends, transparent in the middle.
vec4 tintRamp(float tIn, vec3 tint) {
  float t = fract(tIn);
  vec4 end = vec4(tint, 0.8);
  vec4 mid = vec4(tint, 0.0);
  vec4 lo = mix(end, mid, smoothstep(0.0, 0.5, t));
  vec4 hi = mix(mid, end, smoothstep(0.5, 1.0, t));
  return t < 0.5 ? lo : hi;
}

float crispRing(vec2 p, float width, float radius) {
  float d = ringDistance(p, radius);
  float halfW = max(width * 0.5, 1.0);
  return smoothstep(halfW, 0.0, abs(d));
}

float tiltedRing(vec2 pixel,
                 float width,
                 float radius,
                 float blur,
                 float cosA,
                 float sinA,
                 vec2 offset) {
  vec2 rotated = vec2(offset.x * cosA - offset.y * sinA, offset.x * sinA + offset.y * cosA);
  return crispRing(pixel + rotated * blur, width, radius);
}

// Soft ring built from a fixed rotated set of ring samples.
float featheredRing(vec2 pixel,
                    float width,
                    float radius,
                    float blurIn,
                    float cosA,
                    float sinA) {
  float blur = max(blurIn, 0.5);
  float sum = crispRing(pixel, width, radius) * 1.00000000;
  sum += tiltedRing(pixel, width, radius, blur, cosA, sinA, vec2(0.5253, -0.1547)) * 0.54895195;
  sum += tiltedRing(pixel, width, radius, blur, cosA, sinA, vec2(-0.4254, -0.3611)) * 0.53648497;
  sum += tiltedRing(pixel, width, radius, blur, cosA, sinA, vec2(0.0840, 0.6276)) * 0.44848703;
  sum += tiltedRing(pixel, width, radius, blur, cosA, sinA, vec2(-0.6783, 0.2515)) * 0.35109927;
  sum += tiltedRing(pixel, width, radius, blur, cosA, sinA, vec2(-0.2049, -0.8231)) * 0.23717542;
  sum += tiltedRing(pixel, width, radius, blur, cosA, sinA, vec2(0.7975, 0.4521)) * 0.18622469;
  sum += tiltedRing(pixel, width, radius, blur, cosA, sinA, vec2(-0.8654, -0.1832)) * 0.20909663;
  sum += tiltedRing(pixel, width, radius, blur, cosA, sinA, vec2(0.1521, -0.5736)) * 0.49445322;
  sum += tiltedRing(pixel, width, radius, blur, cosA, sinA, vec2(0.5612, 0.2138)) * 0.48611417;
  sum += tiltedRing(pixel, width, radius, blur, cosA, sinA, vec2(-0.1834, 0.3015)) * 0.77952102;
  sum += tiltedRing(pixel, width, radius, blur, cosA, sinA, vec2(-0.4421, 0.7531)) * 0.21757231;
  sum += tiltedRing(pixel, width, radius, blur, cosA, sinA, vec2(0.8123, -0.4986)) * 0.16253425;
  sum += tiltedRing(pixel, width, radius, blur, cosA, sinA, vec2(-0.7211, -0.6173)) * 0.16495394;
  sum += tiltedRing(pixel, width, radius, blur, cosA, sinA, vec2(0.2412, -0.9012)) * 0.17540148;
  return sum / 6.22071317;
}

// One premultiplied glow layer; the ramp's alpha fades the middle out.
vec4 lightLayer(float mask, float lit, float fade, float flow, vec3 tint) {
  vec4 ramp = tintRamp((gl_FragCoord.y + flow) / max(uViewport.y, 1.0), tint);
  float alpha = min(mask * clamp(fade, 0.0, 1.0) * lit * ramp.a, 1.0);
  return vec4(ramp.rgb * alpha, alpha);
}

void main() {
  vec2 pixel = gl_FragCoord.xy;
  float angle = grain(pixel) * 6.2831853;
  float cosA = cos(angle);
  float sinA = sin(angle);
  float haloMask = featheredRing(pixel, uHaloWidth, uHaloRadius, uHaloBlur, cosA, sinA);
  float coreMask = featheredRing(pixel, uCoreWidth, uCoreRadius, uCoreBlur, cosA, sinA);

  // While the wave plays, the glow appears only where the front has passed,
  // and a band of light rides the front.
  float reveal = 1.0;
  vec4 band = vec4(0.0);
  if (uWaveAxis.w > 0.5) {
    // Signed distance to the front, positive ahead of it: a ridge with round
    // ends growing from the origin, flattened by the squash and bent by two
    // slow sines.
    vec2 q = pixel - uWaveOrigin.xy;
    vec2 v = vec2(max(abs(q.x * uWaveAxis.x) - uWaveAxis.y, 0.0), q.y);
    float l = max(length(v), 0.001);
    vec2 grad = vec2(v.x * sign(q.x) * uWaveAxis.x, v.y) / l;
    float g = max(length(grad), 0.001);
    // Dips along the front.
    float along = q.x * uWaveAxis.z;
    float wt = uWaveShape.w;
    float bend = 0.6 * sin(along * 0.0062 + wt * 1.3) +
                 0.4 * sin(along * 0.0131 - wt * 1.7 + 1.9);
    float d = (l - uWaveOrigin.z) / g + uWaveShape.z * bend;
    float lead = max(uWaveShape.x, 1.0);
    float tail = max(uWaveShape.y, 1.0);

    reveal = 1.0 - smoothstep(-lead * 0.7, lead * 0.5, d);

    if (uWaveOrigin.w > 0.001 && d < lead) {
      // Short feather ahead of the front, a tail of varying length behind it.
      float lobes = 0.5 + 0.5 * sin(along * 0.0088 + wt * 1.5) *
                              cos(along * 0.0041 - wt * 0.8 + 1.1);
      float a;
      if (d >= 0.0) {
        float k = 1.0 - d / lead;
        a = k * k * k * (k * (k * 6.0 - 15.0) + 10.0);
      } else {
        float tt = clamp(-d / (tail * mix(0.55, 1.25, lobes)), 0.0, 1.0);
        a = pow(1.0 - tt, 2.2);
      }
      // Fainter over the middle of the page than along the edges, so text
      // under the band stays readable.
      a = a * uWaveOrigin.w * mix(0.55, 1.0, haloMask);

      // Dips from the front.
      float dc = d * uWaveAxis.z;
      float tailDips = tail * uWaveAxis.z;
      float w1 = 0.5 + 0.5 * sin(along * 0.0047 + wt * 0.8 + dc * 0.006);
      vec3 col = mix(uWaveNear.rgb, uWaveMid.rgb, w1);
      // Further down the tail, more of the third color shows.
      col = mix(col, uWaveFar.rgb,
                0.8 * clamp(-dc / (tailDips * 0.7), 0.0, 1.0));
      // Lighter rim on the leading edge, near-white core right behind it.
      col = mix(col, mix(uWaveMid.rgb, vec3(1.0), 0.45),
                0.4 * exp(-square((dc - 20.0) / 36.0)));
      col = mix(col, vec3(1.0), 0.55 * exp(-square((dc + 8.0) / 17.0)));
      band = vec4(col * a, a);
    }
  }

  float lit = reveal * uEdgeBoost;
  vec4 halo = lightLayer(haloMask, lit, uHaloFade, uHaloFlow, uHaloTint.rgb);
  vec4 core = lightLayer(coreMask, lit, uCoreFade, uCoreFlow, uCoreTint.rgb);
  vec4 glow = core + halo * (1.0 - core.a);
  // The veil sits under the glow as premultiplied black, drawn in this pass
  // so the compositor needs no extra layer over the page.
  float veil = veilLevel(1.0 - pixel.y / uViewport.y) * clamp(uVeil, 0.0, 1.0);
  glow = glow + vec4(0.0, 0.0, 0.0, veil) * (1.0 - glow.a);
  vec4 wave = band + glow * (1.0 - band.a);

  // After the wave, the light gathers along the top edge into a quiet lamp.
  vec2 pos = gl_FragCoord.xy / uViewport;
  float edgeX = abs(2.0 * pos.x - 1.0);
  float pixelY = gl_FragCoord.y;
  float settleMix = smoothstep(0.0, 1.0, uSettle.x * 1.55 - 0.55 * (1.0 - pos.y));
  float spread = mix(1.6, 0.202, uSettle.y);
  float taper = 1.0 - smoothstep(spread * 0.42, spread, edgeX);
  float top = 1.0 - smoothstep(0.0, uTopDepth, pixelY);
  float lampAlpha = top * taper * 0.56;
  vec4 lamp = vec4(uCoreTint.rgb * lampAlpha, lampAlpha);
  vec4 result = mix(wave, lamp, settleMix);
  gl_FragColor = result * (1.0 - uSettle.z) * uSettle.w;
}
