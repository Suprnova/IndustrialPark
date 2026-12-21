#define MAX_DIRECTIONAL_LIGHTS 8

struct DirectionalLight
{
    float4 Direction;
    float4 Color;
};

cbuffer FrameData : register(b0)
{
    float4 FogColor;
    float FogStart;
    float FogEnd;
    bool FogEnable;
    int DirectionalLightCount;
    DirectionalLight Lights[MAX_DIRECTIONAL_LIGHTS];
    float4 AmbientColor;
};

cbuffer ObjectData : register(b1)
{
    float4x4 WorldViewProj;
    float4x4 World;
    float4 UVAnim;
};

cbuffer SubsetData : register(b2)
{
    float4 MaterialColor;
    float4 SelectedColor;
    float DiffuseMult;
    float AmbientMult;
    float AlphaDiscard;
    bool VertexColorEnable;
    bool LightingEnable;
    bool IgnoreFog;
};


struct VS_IN
{
	float4 position : POSITION;
	float4 color : COLOR;
	float4 texcoord : TEXCOORD;
    float3 normal : NORMAL;
};

struct PS_IN
{
	float4 position : SV_POSITION;
	float4 color : COLOR;
	float4 texcoord : TEXCOORD;
    float3 normal : NORMAL;
    float fogfactor : FOG;
};

Texture2D textureMap;
SamplerState textureSampler;
Texture2D dualTexture : register(t1);
SamplerState dualSampler : register(s1);

struct VS_DUAL_IN
{
    float4 position : POSITION;
    float4 color : COLOR;
    float4 texcoord : TEXCOORD;
    float3 normal : NORMAL;
    float2 dualCoord : TEXCOORD1;
};

struct PS_DUAL_IN
{
    float4 position : SV_POSITION;
    float4 color : COLOR;
    float4 texcoord : TEXCOORD;
    float2 dualCoord : TEXCOORD1;
    float fogfactor : FOG;
};

PS_IN VS(VS_IN input)
{
	PS_IN output = (PS_IN)0;
	
    output.position = mul(WorldViewProj, input.position);
	output.texcoord = input.texcoord + UVAnim;
    output.normal = normalize(mul((float3x3)World, input.normal));
    float fogSpan = FogEnd - FogStart;
    if (!FogEnable || fogSpan <= 0.0)
        output.fogfactor = 1.0;
    else
        output.fogfactor = saturate((FogEnd - output.position.z) / fogSpan);
    
    float4 finalColor;
    if (dot(SelectedColor, SelectedColor) == 0)
    {
        finalColor = VertexColorEnable ? input.color : (LightingEnable ? float4(0, 0, 0, 1) : float4(1, 1, 1, 1));
        
        if (LightingEnable)
        {
            finalColor.rgb += AmbientColor.rgb * AmbientMult;
        
            float3 lightColor = float3(0, 0, 0);
            for (int i = 0; i < DirectionalLightCount; i++)
            {
                DirectionalLight light = Lights[i];
                lightColor += max(dot(output.normal, light.Direction.xyz), 0.0) * light.Color.rgb;
            }
            lightColor = min(lightColor, float3(1, 1, 1));
            finalColor.rgb += lightColor * DiffuseMult;
        }
    
        finalColor *= MaterialColor;
    }
    else
    {
        finalColor = SelectedColor;
        finalColor.a = 1.0;
    }
    
    output.color = finalColor;

	return output;
}

PS_DUAL_IN VS_Dual(VS_DUAL_IN input)
{
    VS_IN baseInput;
    baseInput.position = input.position;
    baseInput.color = input.color;
    baseInput.texcoord = input.texcoord;
    baseInput.normal = input.normal;
    PS_IN baseOutput = VS(baseInput);
    PS_DUAL_IN output;
    output.position = baseOutput.position;
    output.color = baseOutput.color;
    output.texcoord = baseOutput.texcoord;
    output.dualCoord = input.dualCoord;
    output.fogfactor = baseOutput.fogfactor;
    return output;
}

float4 FinishPS(float4 color, float fogfactor, float4 texel)
{
    float4 finalColor = color * texel;
	
    // TODO
	// Only testing the alpha channel causes certain tikis in movie to disappear
	// We discard fully transparent pixels with no RGB values
    if (dot(finalColor, finalColor) == 0)
        discard;
    //if (!(finalColor.a > AlphaDiscard))
    //    discard;

    if (FogEnable && !IgnoreFog)
        finalColor.rgb = fogfactor * finalColor.rgb + (1.0 - fogfactor) * FogColor.rgb;
	
    return finalColor;
}

float4 PS(PS_IN input) : SV_Target
{
    return FinishPS(input.color, input.fogfactor, textureMap.Sample(textureSampler, input.texcoord));
}

float4 PS_Dual(PS_DUAL_IN input) : SV_Target
{
    float4 baseColor = input.color * textureMap.Sample(textureSampler, input.texcoord);
    if (dot(baseColor, baseColor) == 0)
        discard;
    float4 color = dualTexture.Sample(dualSampler, input.dualCoord);
    if (FogEnable && !IgnoreFog)
        color.rgb = input.fogfactor * color.rgb + (1.0 - input.fogfactor) * FogColor.rgb;
    return color;
}