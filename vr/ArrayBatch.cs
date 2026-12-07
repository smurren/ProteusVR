using System;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
using HarmonyLib;
using Tao.OpenGl;
using Wuwei.Drawing;

namespace ProteusVR
{
    internal static class ArrayBatch
    {
        [ThreadStatic] internal static StreamingBatches Stream;
        internal static readonly Action<Blitter> Draw = Bind();
        internal static void Prepare() { System.Runtime.CompilerServices.RuntimeHelpers.PrepareDelegate(Draw); }

        private static Action<Blitter> Bind()
        {
            var method = new DynamicMethod("DrawPinnedVegetationBatch", typeof(void), new[] { typeof(Blitter) }, typeof(ArrayBatch), true);
            ILGenerator il = method.GetILGenerator();
            var vertices = EmitPinnedArray(il, "mVerts", "x", "y", "z");
            var colors = EmitPinnedArray(il, "mColours", "r", "g", "b", "a");
            var texcoords = EmitPinnedArray(il, "mTexCoords", "u", "v");
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldfld, AccessTools.Field(typeof(Blitter), "mVertexCounter"));
            il.Emit(OpCodes.Call, AccessTools.Method(typeof(ArrayBatch), "DrawPinned"));
            foreach (var local in new[] { vertices, colors, texcoords })
            {
                il.Emit(OpCodes.Ldc_I4_0);
                il.Emit(OpCodes.Conv_U);
                il.Emit(OpCodes.Stloc, local);
            }
            il.Emit(OpCodes.Ret);
            return (Action<Blitter>)method.CreateDelegate(typeof(Action<Blitter>));
        }

        private static LocalBuilder EmitPinnedArray(ILGenerator il, string name, params string[] components)
        {
            FieldInfo field = AccessTools.Field(typeof(Blitter), name);
            Type element = field.FieldType.GetElementType();
            if (Marshal.SizeOf(element) != components.Length * sizeof(float))
                throw new InvalidOperationException("Unexpected blitter array stride for " + name);
            for (int i = 0; i < components.Length; i++)
                if (Marshal.OffsetOf(element, components[i]).ToInt32() != i * sizeof(float) ||
                    AccessTools.Field(element, components[i]).FieldType != typeof(float))
                    throw new InvalidOperationException("Unexpected blitter attribute layout for " + name);

            // A pinned managed byref stays live until the delegate returns. GL consumes
            // client storage in DrawArrays and its pointer state is restored before return.
            LocalBuilder pinned = il.DeclareLocal(element.MakeByRefType(), true);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldfld, field);
            il.Emit(OpCodes.Ldc_I4_0);
            il.Emit(OpCodes.Ldelema, element);
            il.Emit(OpCodes.Stloc, pinned);
            il.Emit(OpCodes.Ldloc, pinned);
            il.Emit(OpCodes.Conv_I);
            return pinned;
        }

        private static unsafe void DrawPinned(IntPtr vertices, IntPtr colors, IntPtr uvs, int count)
        {
            if (Stream == null || !Stream.TryDraw(vertices, colors, uvs, count))
            {
                Gl.glPushClientAttrib(Gl.GL_CLIENT_VERTEX_ARRAY_BIT);
                try
                {
                    Gl.glBindBuffer(Gl.GL_ARRAY_BUFFER, 0);
                    Gl.glClientActiveTexture(Gl.GL_TEXTURE0);
                    Gl.glEnableClientState(Gl.GL_VERTEX_ARRAY);
                    Gl.glEnableClientState(Gl.GL_COLOR_ARRAY);
                    Gl.glEnableClientState(Gl.GL_TEXTURE_COORD_ARRAY);
                    Gl.glVertexPointer(3, Gl.GL_FLOAT, 0, vertices);
                    Gl.glColorPointer(4, Gl.GL_FLOAT, 0, colors);
                    Gl.glTexCoordPointer(2, Gl.GL_FLOAT, 0, uvs);
                    Gl.glDrawArrays(Gl.GL_QUADS, 0, count);
                }
                finally { Gl.glPopClientAttrib(); }
            }
            float* lastColor = (float*)colors + (count - 1) * 4;
            float* lastUv = (float*)uvs + (count - 1) * 2;
            Gl.glColor4f(lastColor[0], lastColor[1], lastColor[2], lastColor[3]);
            Gl.glTexCoord2f(lastUv[0], lastUv[1]);
        }
    }
}
