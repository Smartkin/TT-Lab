using System;
using System.Collections.Generic;
using Twinsanity.TwinsanityInterchange.Common;

namespace Twinsanity.TwinsanityInterchange.Interfaces
{
    public interface ITwinPSF : ITwinItem
    {
        /// <summary>
        /// Font pages
        /// </summary>
        public List<ITwinPTC> FontPages { get; set; }
        /// <summary>
        /// ASCII table ordered data for where characters are on the texture
        /// </summary>
        public List<VectorCharacterData> CharacterData { get; set; }
        /// <summary>
        /// The character of the first glyph (Font::firstCharacter): a character's glyph is its code minus this, a character before it
        /// or past the glyphs draws the first glyph (GlyphIndex). The space (32) in the game's fonts
        /// </summary>
        public Int32 FirstCharacter { get; set; }
    }
}
