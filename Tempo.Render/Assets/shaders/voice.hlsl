cbuffer Voice : register(b0)
{
	float2 Size;
	float Time;
	float Level;
	float3 Primary;
	float Open;
	float3 Secondary;
	float Burst;
	float3 Tertiary;
	float Calm;
};

float4 Corner(uint id : SV_VertexID) : SV_Position
{
	return float4(id == 2 ? 3.0 : -1.0, id == 1 ? 3.0 : -1.0, 0.0, 1.0);
}

float3 Tint(float at)
{
	float3 first = lerp(Primary, Secondary, saturate(at * 2.0));
	return lerp(first, Tertiary, saturate(at * 2.0 - 1.0));
}

float3 Fluid(float2 at, float depth)
{
	float2 flow = at * (1.9 - 0.8 * depth);

	for (int i = 1; i < 6; i++) flow += float2(sin(flow.y * i * 1.25 + Time * 0.9 + i), cos(flow.x * i * 1.1 - Time * 1.1 + i * 2.1)) * (0.6 + Level * 0.35) / i;

	float wave = 0.5 + 0.5 * sin(flow.x * 1.3 + flow.y);
	float fold = 0.5 + 0.5 * cos(flow.y * 1.6 - flow.x * 0.7 + Time * 0.4);
	float3 colour = Tint(wave);
	return colour * (0.45 + 0.9 * fold * fold) + pow(fold, 9.0) * 0.45;
}

float4 Paint(float4 position : SV_Position) : SV_Target
{
	float2 at = (position.xy - Size * float2(0.5, 0.36)) / (Size.y * 0.5);
	float distance = length(at);
	float angle = atan2(at.y, at.x);
	float ripple = sin(angle * 3.0 + Time * 1.3) * 0.5 + sin(angle * 5.0 - Time * 2.1) * 0.3 + sin(angle * 2.0 + Time * 0.8) * 0.4;
	float radius = max(0.36 * Open * (1.0 + Level * 0.24 + ripple * (0.018 + 0.09 * Level) * (1.0 - Calm)), 0.001);
	float soft = 2.5 / Size.y;

	float2 inner = at / radius;
	float depth = sqrt(saturate(1.0 - dot(inner, inner)));
	float3 normal = float3(inner, depth);
	float3 orb = Fluid(inner, depth) * (0.5 + 0.65 * depth);
	orb += lerp(Primary, 1.0, 0.4) * pow(1.0 - depth, 2.6) * 0.85;
	orb += pow(saturate(dot(normal, normalize(float3(-0.45, -0.7, 0.75)))), 34.0) * 0.8;
	orb *= lerp(1.0, 0.42, Calm);
	float inside = smoothstep(soft, -soft, distance - radius);

	float outside = max(distance - radius, 0.0);
	float halo = (exp(-outside * (7.5 - 3.0 * Level)) * (0.38 + 0.6 * Level) + exp(-outside * 2.6) * 0.12) * Open;
	float3 light = Tint(0.5 + 0.5 * sin(angle + Time * 0.6)) * halo;

	float reach = exp(-at.x * at.x * 0.42) * Open * (1.0 - Calm * 0.85);
	float swing = (0.035 + 0.34 * Level) * saturate(abs(at.x) * 1.4);

	for (int i = 0; i < 4; i++) {
		float wave = sin(at.x * (2.3 + i * 0.8) + Time * (1.9 + i * 0.45) * (i == 1 || i == 3 ? -1.0 : 1.0) + i * 1.7) * swing * (1.0 - i * 0.14);
		float strand = 0.0065 / (abs(at.y - wave) + 0.0065);
		light += Tint(i / 3.0) * (strand * strand * 0.75 + strand * 0.13) * reach;
	}

	float ring = radius + (1.0 - (1.0 - Burst) * (1.0 - Burst)) * 1.1;
	light += Tint(0.3) * exp(-abs(distance - ring) * 26.0) * (1.0 - Burst) * step(0.001, Burst) * 0.9;

	float2 shade = at * float2(0.42, 0.8) - float2(0.0, 0.24);
	float shadow = (1.0 - pow(1.0 - exp(-dot(shade, shade) * 2.4), 3.0)) * 0.95 * Open;

	float2 border = min(position.xy, Size - position.xy) / (Size.y * 0.16);
	float edge = smoothstep(0.0, 1.0, border.x * 0.5) * smoothstep(0.0, 1.0, border.y);
	float3 colour = lerp(light, orb, inside * Open);
	float alpha = saturate(max(max(shadow, inside * Open), max(light.r, max(light.g, light.b)) * 0.7));
	float grain = (frac(sin(dot(position.xy, float2(12.9898, 78.233))) * 43758.5453) - 0.5) / 255.0;
	return float4(saturate(colour + grain * alpha), alpha) * edge;
}
