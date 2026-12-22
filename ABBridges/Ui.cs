// AB Bridges - the font of every window. The windows are laid out in pixels, so their text is in pixels too: a font in
// points grows with the Windows display scale (125 %, 150 %) while the fields do not, and the text runs over the next field.
using System.Drawing;

namespace ABBridges
{
    internal static class Ui
    {
        private const float Px = 96f / 72f * 1.08f;                        // 9 pt = 13 px on every screen
        public static Font F(string family, float pt, FontStyle style = FontStyle.Regular) => new Font(family, pt * Px, style, GraphicsUnit.Pixel);
        public static Font F(FontFamily family, float pt, FontStyle style = FontStyle.Regular) => new Font(family, pt * Px, style, GraphicsUnit.Pixel);
    }
}
