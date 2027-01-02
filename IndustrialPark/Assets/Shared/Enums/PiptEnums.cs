namespace IndustrialPark.Assets;

public enum PIPTLayerType
{
    FIRST = 0,
    PREPICKUP = 1,
    POSTPICKUP = 2,
    PREOOB = 3,
    POSTOOB = 4,
    PRECUTSCENE = 5,
    POSTCUTSCENE = 6,
    PRENPC = 7,
    POSTNPC = 8,
    PRESHADOW = 9,
    POSTSHADOW = 10,
    PREFX = 11,
    POSTFX = 12,
    PREPARTICLES = 13,
    POSTPARTICLES = 14,
    PRENORMAL4 = 15,
    PRENORMAL3 = 16,
    PRENORMAL2 = 17,
    PRENORMAL = 18,
    NORMAL = 19,
    POSTNORMAL = 20,
    POSTNORMAL2 = 21,
    POSTNORMAL3 = 22,
    POSTNORMAL4 = 23,
    PREPTANK = 24,
    POSTPTANK = 25,
    PREDECAL = 26,
    POSTDECAL = 27,
    PRELASTFX = 28,
    POSTLASTFX = 29,
    PRELAST = 30,
    LAST = 31
}

public enum BlendFactorType
{
    None = 0x00,
    Zero = 0x01,
    One = 0x02,
    SourceColor = 0x03,
    InverseSourceColor = 0x04,
    SourceAlpha = 0x05,
    InverseSourceAlpha = 0x06,
    DestinationAlpha = 0x07,
    InverseDestinationAlpha = 0x08,
    DestinationColor = 0x09,
    InverseDestinationColor = 0x0A,
    SourceAlphaSaturated = 0x0B,
    Unknown12 = 12,
    Unknown13 = 13,
    Unknown14 = 14,
    Unknown15 = 15
}

public enum PiptPreset
{
    None = 0,
    Default = 9961474,
    VertexColors = 9961538,
    AlphaBlend = 9987330,
    AlphaBlendVertexColors = 9987394,
    AdditiveAlpha = 10036486,
    AdditiveAlphaVertexColors = 10036550,
}

public enum LightingMode
{
    LightKit = 0,
    Prelight = 1,
    Both = 2,
    Unknown = 3
}

public enum PiptCullMode
{
    Unknown = 0,
    None = 1,
    Back = 2,
    BackThenFront = 3
}

public enum ZWriteMode
{
    Enabled = 0,
    Disabled = 1,
    ZFirst = 2,
    Unknown = 3
}

public enum PipePipeline
{
    Default = 0,
    Cull = 1,
    Clip = 2,
    Both = 3,
    Clone = 4,
    Unknown5 = 5,
    Unknown6 = 6,
    Unknown7 = 7
}

public enum PipeForceOpaque
{
    None = 0,
    Blend = 1,
    Always = 2,
    Unknown = 3
}

public enum PipeMaterialEffect
{
    None = 0,
    UVAnimation = 1,
    DualUVAnimation = 2,
    Unknown = 3
}
