using System;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;

namespace GradualSeasons
{
    /// <summary>Sends pixels to a texture on the graphics card without making the game wait for the graphics card to finish everything else first.</summary>
    /// <remarks>
    /// The game's graphics library (MonoGame, with OpenGL) ends every <see cref="Texture2D.SetData{T}(int, Rectangle?, T[], int, int)"/> with
    /// <c>glFinish</c>, which makes the game wait until the graphics card has finished all the drawing queued so far (with vsync, up to a
    /// frame or two). That made the tiles this mod sends while you walk stutter, most of all at high refresh rates. On the game's own
    /// thread OpenGL already does an upload before any later drawing that uses the texture, so the wait isn't needed: this calls the
    /// same OpenGL upload MonoGame uses, without it. It's only used if MonoGame's own functions can be found and a test upload reads
    /// back exactly right; otherwise every upload goes through <see cref="Texture2D.SetData{T}(int, Rectangle?, T[], int, int)"/> as usual.
    /// </remarks>
    internal static class TextureUpload
    {
        /*********
        ** Fields
        *********/
        /// <summary>OpenGL's <c>glTexSubImage2D</c> through MonoGame (target, level, x, y, width, height, format, type, data).</summary>
        private delegate void TexSubImage2DCall(int target, int level, int x, int y, int width, int height, int format, int type, IntPtr data);

        /// <summary>Whether the direct upload was tried, and whether it works.</summary>
        private static bool Tried, Works;

        /// <summary>MonoGame's OpenGL calls and texture fields (see <see cref="Prepare"/>).</summary>
        private static Action<int, int>? BindTexture;
        private static Action<int, int>? PixelStore;
        private static TexSubImage2DCall? TexSubImage2D;
        private static Func<int>? GetBoundTexture2D;
        private static Func<bool>? IsOnUIThread;
        private static FieldInfo? GlTexture, GlFormat, GlType;
        private static int Texture2DTarget, UnpackAlignment;

        /// <summary>Encapsulates monitoring and logging (set by the mod on launch).</summary>
        internal static IMonitor? Monitor;


        /*********
        ** Public methods
        *********/
        /// <summary>Replace an area of a texture's pixels.</summary>
        /// <param name="texture">The texture (a plain colour texture, like the ones this mod creates).</param>
        /// <param name="area">The area to replace.</param>
        /// <param name="pixels">The new pixels, row by row (the area's width per row).</param>
        /// <param name="count">The number of pixels to send (the area's width times its height).</param>
        public static void SetData(Texture2D texture, Rectangle area, Color[] pixels, int count)
        {
            if (!Tried)
                Prepare(texture.GraphicsDevice);
            if (Works && texture.Format == SurfaceFormat.Color && IsOnUIThread!() && TrySend(texture, area, pixels))
                return;
            texture.SetData(0, area, pixels, 0, count);
        }


        /*********
        ** Private methods
        *********/
        /// <summary>Send pixels to a texture with OpenGL directly.</summary>
        /// <returns>Whether they were sent (otherwise nothing was done).</returns>
        private static bool TrySend(Texture2D texture, Rectangle area, Color[] pixels)
        {
            int id = (int)GlTexture!.GetValue(texture)!;
            if (id <= 0)
                return false; // (not made on the graphics card yet)
            int format = Convert.ToInt32(GlFormat!.GetValue(texture));
            int type = Convert.ToInt32(GlType!.GetValue(texture));

            GCHandle handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
            try
            {
                // the same steps as MonoGame's SetData, without glFinish at the end
                int bound = GetBoundTexture2D!();
                if (bound != id)
                    BindTexture!(Texture2DTarget, id);
                PixelStore!(UnpackAlignment, 4);
                TexSubImage2D!(Texture2DTarget, 0, area.X, area.Y, area.Width, area.Height, format, type, handle.AddrOfPinnedObject());
                if (bound != id)
                    BindTexture!(Texture2DTarget, bound);
                return true;
            }
            finally
            {
                handle.Free();
            }
        }

        /// <summary>Find MonoGame's OpenGL calls, and check a test upload reads back exactly right.</summary>
        private static void Prepare(GraphicsDevice device)
        {
            Tried = true;
            try
            {
                Assembly monoGame = typeof(Texture2D).Assembly;
                Type? gl = monoGame.GetType("MonoGame.OpenGL.GL");
                Type? target = monoGame.GetType("MonoGame.OpenGL.TextureTarget");
                Type? store = monoGame.GetType("MonoGame.OpenGL.PixelStoreParameter");
                Type? extensions = monoGame.GetType("Microsoft.Xna.Framework.Graphics.GraphicsExtensions");
                Type? threading = monoGame.GetType("Microsoft.Xna.Framework.Threading");
                if (gl is null || target is null || store is null || extensions is null || threading is null)
                {
                    Log("MonoGame's OpenGL calls weren't found");
                    return;
                }

                BindTexture = MakeCall<Action<int, int>>(gl.GetField("BindTexture", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic));
                PixelStore = MakeCall<Action<int, int>>(gl.GetField("PixelStore", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic));
                TexSubImage2D = MakeCall<TexSubImage2DCall>(gl.GetField("TexSubImage2D", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic));
                GetBoundTexture2D = (Func<int>?)extensions.GetMethod("GetBoundTexture2D", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.CreateDelegate(typeof(Func<int>));
                IsOnUIThread = (Func<bool>?)threading.GetMethod("IsOnUIThread", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null)?.CreateDelegate(typeof(Func<bool>));
                GlTexture = typeof(Texture).GetField("glTexture", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                GlFormat = typeof(Texture).GetField("glFormat", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                GlType = typeof(Texture).GetField("glType", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                Texture2DTarget = Convert.ToInt32(Enum.Parse(target, "Texture2D"));
                UnpackAlignment = Convert.ToInt32(Enum.Parse(store, "UnpackAlignment"));
                if (BindTexture is null || PixelStore is null || TexSubImage2D is null || GetBoundTexture2D is null || IsOnUIThread is null || GlTexture is null || GlFormat is null || GlType is null)
                {
                    Log("some of MonoGame's OpenGL calls weren't found");
                    return;
                }
                if (!IsOnUIThread())
                {
                    Tried = false; // (try again from the game's own thread)
                    return;
                }

                // a test upload to a texture made the same way as the mod's, read back
                using RenderTarget2D test = new(device, 8, 4, false, SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.PreserveContents);
                Color[] blank = new Color[8 * 4];
                test.SetData(blank);
                Color[] pattern = new Color[4 * 2];
                for (int i = 0; i < pattern.Length; i++)
                    pattern[i] = new Color(i * 31 % 256, 255 - i * 17, i * 7, 255 - i);
                Rectangle area = new(3, 1, 4, 2);
                if (!TrySend(test, area, pattern))
                {
                    Log("the test texture couldn't be reached");
                    return;
                }
                Color[] back = new Color[8 * 4];
                test.GetData(back);
                for (int y = 0; y < 4; y++)
                {
                    for (int x = 0; x < 8; x++)
                    {
                        Color expected = area.Contains(x, y) ? pattern[(y - area.Y) * area.Width + x - area.X] : blank[y * 8 + x];
                        if (back[y * 8 + x] != expected)
                        {
                            Log("a test upload didn't read back the same");
                            return;
                        }
                    }
                }

                Works = true;
                Monitor?.Log("Tiles are sent to the graphics card without waiting for it to finish drawing (a test upload read back exactly).", LogLevel.Trace);
            }
            catch (Exception ex)
            {
                Works = false;
                Log($"of an error: {ex.Message}");
            }
        }

        /// <summary>Make a typed call to one of MonoGame's OpenGL functions, passing its enums as numbers.</summary>
        /// <typeparam name="TCall">The call's type, with an <see cref="int"/> for each enum.</typeparam>
        /// <param name="field">The field holding MonoGame's delegate for the function.</param>
        private static TCall? MakeCall<TCall>(FieldInfo? field) where TCall : Delegate
        {
            MethodInfo? invoke = field?.FieldType.GetMethod("Invoke");
            MethodInfo callInvoke = typeof(TCall).GetMethod("Invoke")!;
            if (field is null || invoke is null)
                return null;
            ParameterInfo[] theirs = invoke.GetParameters();
            ParameterInfo[] ours = callInvoke.GetParameters();
            if (theirs.Length != ours.Length)
                return null;

            ParameterExpression[] parameters = new ParameterExpression[ours.Length];
            Expression[] arguments = new Expression[ours.Length];
            for (int i = 0; i < ours.Length; i++)
            {
                parameters[i] = Expression.Parameter(ours[i].ParameterType, ours[i].Name);
                Type wanted = theirs[i].ParameterType;
                if (wanted == ours[i].ParameterType)
                    arguments[i] = parameters[i];
                else if (wanted.IsEnum && Enum.GetUnderlyingType(wanted) == typeof(int) && ours[i].ParameterType == typeof(int))
                    arguments[i] = Expression.Convert(parameters[i], wanted);
                else
                    return null;
            }
            return Expression.Lambda<TCall>(Expression.Invoke(Expression.Field(null, field), arguments), parameters).Compile();
        }

        /// <summary>Note why tiles are sent the usual way.</summary>
        private static void Log(string reason)
        {
            Works = false;
            Monitor?.Log($"Tiles are sent to the graphics card the usual way, because {reason}.", LogLevel.Trace);
        }
    }
}
