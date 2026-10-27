namespace TT_Lab.Attributes;

/// <summary>
/// The keys of TT Lab's own editors, which data names (<see cref="EditableAttribute.Editor"/>, <see cref="EditorParams.ElementEditor"/>)
/// without knowing them: each is its editor desc's name without "EditorDesc", TT Lab's editor part maps them to the descs. A plugin's
/// editor part registers keys of its own, its plugin's ID and a '/' first (<c>smartkin.notes/color</c>), with
/// <c>EditorDescRegistry.RegisterEditor</c>
/// </summary>
public static class EditorKeys
{
    /// <summary>
    /// A material's activated shaders: the types its shaders have, which building writes
    /// </summary>
    public const string ActivatedShaders = nameof(ActivatedShaders);
    /// <summary>
    /// A value the game keeps in 65536ths of a turn, edited in degrees (any integer type)
    /// </summary>
    public const string Angle = nameof(Angle);
    /// <summary>
    /// A behaviour graph's script, as code, as a blueprint or both
    /// </summary>
    public const string Behaviour = nameof(Behaviour);
    /// <summary>
    /// A chunk's resources shown like the project tree, a folder for each kind
    /// </summary>
    public const string ChunkResources = nameof(ChunkResources);
    /// <summary>
    /// A script in the code editor, in the document's side pane (with <see cref="EditorParams.ValidateAgentLabCode"/>, checked live)
    /// </summary>
    public const string Code = nameof(Code);
    /// <summary>
    /// A system of the default chunk's particles picked by name, kept as its index
    /// </summary>
    public const string DefaultParticleSystem = nameof(DefaultParticleSystem);
    /// <summary>
    /// A scenery's fog, one of the game's fog tables picked by name
    /// </summary>
    public const string Fog = nameof(Fog);
    /// <summary>
    /// A font's pages with their characters' boxes, and the character table
    /// </summary>
    public const string Font = nameof(Font);
    /// <summary>
    /// A layout's index, the layouts named after what the game keeps in each
    /// </summary>
    public const string Layout = nameof(Layout);
    /// <summary>
    /// A light's color picked as a color, its brightness left to the light's intensity
    /// </summary>
    public const string LightColor = nameof(LightColor);
    /// <summary>
    /// A game object's sub type, picked from what its type has
    /// </summary>
    public const string ObjectSubType = nameof(ObjectSubType);
    /// <summary>
    /// A model slot's animation, picked from its model's animations with a search
    /// </summary>
    public const string OgiAnimation = nameof(OgiAnimation);
    /// <summary>
    /// A model's animations, played in its viewer
    /// </summary>
    public const string OgiAnimations = nameof(OgiAnimations);
    /// <summary>
    /// A particle system's blend mode, picked by name
    /// </summary>
    public const string ParticleBlendMode = nameof(ParticleBlendMode);
    /// <summary>
    /// A particle system's curve, edited on a graph
    /// </summary>
    public const string ParticleCurve = nameof(ParticleCurve);
    /// <summary>
    /// A particle system's draw list, picked by name
    /// </summary>
    public const string ParticleDrawList = nameof(ParticleDrawList);
    /// <summary>
    /// A particle system's colors over its life, edited on a gradient bar
    /// </summary>
    public const string ParticleGradient = nameof(ParticleGradient);
    /// <summary>
    /// The system a particle emitter plays, its chunk's or the default chunk's, picked by name
    /// </summary>
    public const string ParticleSystem = nameof(ParticleSystem);
    /// <summary>
    /// A particle system's name, unique in its chunk
    /// </summary>
    public const string ParticleSystemName = nameof(ParticleSystemName);
    /// <summary>
    /// A particle system's picture, a rectangle on one of the default chunk's texture pages
    /// </summary>
    public const string ParticleTexture = nameof(ParticleTexture);
    /// <summary>
    /// A PSM's picture, shown and replaced as its tiles laid out
    /// </summary>
    public const string Psm = nameof(Psm);
    /// <summary>
    /// A material's render bucket, picked from the game's 28
    /// </summary>
    public const string RenderBucket = nameof(RenderBucket);
    /// <summary>
    /// A sound's pitch, picked as a sample rate
    /// </summary>
    public const string SampleRate = nameof(SampleRate);
    /// <summary>
    /// The save icon's animation, played in its viewport
    /// </summary>
    public const string SaveIconAnimation = nameof(SaveIconAnimation);
    /// <summary>
    /// A shader's animation, its tracks edited on a timeline
    /// </summary>
    public const string ShaderAnimation = nameof(ShaderAnimation);
    /// <summary>
    /// A sound's waveform with its loop, played and replaced
    /// </summary>
    public const string SoundEffect = nameof(SoundEffect);
    /// <summary>
    /// A camera spline's sample: its place, whether it's a key, its offset and share
    /// </summary>
    public const string SplineSample = nameof(SplineSample);
    /// <summary>
    /// A text file of the game, typed and shown in the game's fonts
    /// </summary>
    public const string TextFile = nameof(TextFile);
    /// <summary>
    /// A texture's picture, shown level by level the way building makes it
    /// </summary>
    public const string Texture = nameof(Texture);
    /// <summary>
    /// The behaviour runner a trigger message starts its behaviour on, picked by name
    /// </summary>
    public const string TriggerMessageRunner = nameof(TriggerMessageRunner);
}
