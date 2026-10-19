using System;
using System.Collections.Generic;
using Twinsanity.TwinsanityInterchange.Common;
using static Twinsanity.TwinsanityInterchange.Enumerations.Enums;

namespace Twinsanity.TwinsanityInterchange.Interfaces.Items
{
    public interface ITwinMaterial : ITwinItem
    {
        /// <summary>
        /// Bitmap of the activated shaders
        /// </summary>
        AppliedShaders ActivatedShaders { get; set; }
        /// <summary>
        /// Which of the game's 28 render buckets the material's draws go into (Material::bucket), drawn in bucket order
        /// </summary>
        UInt32 RenderBucket { get; set; }
        /// <summary>
        /// Name of the material
        /// </summary>
        String Name { get; set; }
        /// <summary>
        /// List of shaders to apply
        /// </summary>
        List<TwinShader> Shaders { get; set; }
    }
}
