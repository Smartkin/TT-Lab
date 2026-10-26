namespace TT_Lab.Attributes;

// The editors data names ([Editable(Editor = ...)], EditorParams.ElementEditor) without knowing them: each is its editor desc's name without
// "EditorDesc", the editor maps them to the descs (EditorDescRegistry), a plugin registers keys of its own
public static class EditorKeys
{
    public const string ActivatedShaders = nameof(ActivatedShaders);
    public const string Angle = nameof(Angle);
    public const string Behaviour = nameof(Behaviour);
    public const string ChunkResources = nameof(ChunkResources);
    public const string Code = nameof(Code);
    public const string DefaultParticleSystem = nameof(DefaultParticleSystem);
    public const string Fog = nameof(Fog);
    public const string Font = nameof(Font);
    public const string Layout = nameof(Layout);
    public const string LightColor = nameof(LightColor);
    public const string ObjectSubType = nameof(ObjectSubType);
    public const string OgiAnimation = nameof(OgiAnimation);
    public const string OgiAnimations = nameof(OgiAnimations);
    public const string ParticleBlendMode = nameof(ParticleBlendMode);
    public const string ParticleCurve = nameof(ParticleCurve);
    public const string ParticleDrawList = nameof(ParticleDrawList);
    public const string ParticleGradient = nameof(ParticleGradient);
    public const string ParticleSystem = nameof(ParticleSystem);
    public const string ParticleSystemName = nameof(ParticleSystemName);
    public const string ParticleTexture = nameof(ParticleTexture);
    public const string Psm = nameof(Psm);
    public const string RenderBucket = nameof(RenderBucket);
    public const string SampleRate = nameof(SampleRate);
    public const string SaveIconAnimation = nameof(SaveIconAnimation);
    public const string ShaderAnimation = nameof(ShaderAnimation);
    public const string SoundEffect = nameof(SoundEffect);
    public const string SplineSample = nameof(SplineSample);
    public const string TextFile = nameof(TextFile);
    public const string Texture = nameof(Texture);
    public const string TriggerMessageRunner = nameof(TriggerMessageRunner);
}
