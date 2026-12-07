using System;
using System.Runtime.InteropServices;
using ProteusVR.OpenVrProbe;
using Tao.OpenGl;

namespace ProteusVR
{
    internal sealed class StreamingBatches : IDisposable
    {
        private const int Slots = 4, VerticesPerSlot = 98304, Capacity = Slots * VerticesPerSlot;
        private const int Positions = 0, Colors = Capacity * 12, Uvs = Colors + Capacity * 16;
        private const int Bytes = Uvs + Capacity * 8;
        private const int MappingFlags = 0x0002 | 0x0040 | 0x0080; // write, persistent, coherent
        private const int VaoBinding = 0x85B5, BufferBinding = 0x8894;
        private readonly IntPtr context;
        private readonly VertexArray bindVao;
        private readonly VertexArrayNames deleteVao;
        private readonly Fence fence;
        private readonly Wait wait;
        private readonly DeleteFence deleteFence;
        private readonly IntPtr[] retirement = new IntPtr[Slots];
        private int vao, buffer, nextSlot, slot = -1, used;
        private IntPtr map;
        internal long Draws { get; private set; }
        internal long Fallbacks { get; private set; }
        internal int PeakVertices { get; private set; }

        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate void Storage(int target, IntPtr size, IntPtr data, int flags);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate IntPtr Map(int target, IntPtr offset, IntPtr size, int flags);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate void VertexArray(int name);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate void VertexArrayNames(int count, ref int name);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate IntPtr Fence(int condition, int flags);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int Wait(IntPtr sync, int flags, ulong timeout);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate void DeleteFence(IntPtr sync);

        internal StreamingBatches()
        {
            var version = Gl.glGetString(Gl.GL_VERSION);
            Version parsed;
            if (string.IsNullOrEmpty(version) || !Version.TryParse(version.Split(' ')[0], out parsed) || parsed < new Version(4, 4))
                throw new InvalidOperationException("Persistent streaming trial requires compatibility OpenGL 4.4.");
            context = GameGl.CurrentContext();
            var storage = Load<Storage>("glBufferStorage");
            var mapRange = Load<Map>("glMapBufferRange");
            var genVao = Load<VertexArrayNames>("glGenVertexArrays");
            bindVao = Load<VertexArray>("glBindVertexArray");
            deleteVao = Load<VertexArrayNames>("glDeleteVertexArrays");
            fence = Load<Fence>("glFenceSync");
            wait = Load<Wait>("glClientWaitSync");
            deleteFence = Load<DeleteFence>("glDeleteSync");
            int previousBuffer, previousVao, clientUnit;
            Gl.glGetIntegerv(BufferBinding, out previousBuffer);
            Gl.glGetIntegerv(VaoBinding, out previousVao);
            Gl.glGetIntegerv(0x84E1, out clientUnit);
            try
            {
                genVao(1, ref vao);
                bindVao(vao);
                Gl.glGenBuffers(1, out buffer);
                Gl.glBindBuffer(Gl.GL_ARRAY_BUFFER, buffer);
                storage(Gl.GL_ARRAY_BUFFER, (IntPtr)Bytes, IntPtr.Zero, MappingFlags);
                GameGl.Check("allocating vegetation stream");
                map = mapRange(Gl.GL_ARRAY_BUFFER, IntPtr.Zero, (IntPtr)Bytes, MappingFlags);
                if (map == IntPtr.Zero) throw new InvalidOperationException("Vegetation stream mapping failed.");
                Gl.glClientActiveTexture(Gl.GL_TEXTURE0);
                Gl.glEnableClientState(Gl.GL_VERTEX_ARRAY);
                Gl.glEnableClientState(Gl.GL_COLOR_ARRAY);
                Gl.glEnableClientState(Gl.GL_TEXTURE_COORD_ARRAY);
                Gl.glVertexPointer(3, Gl.GL_FLOAT, 0, (IntPtr)Positions);
                Gl.glColorPointer(4, Gl.GL_FLOAT, 0, (IntPtr)Colors);
                Gl.glTexCoordPointer(2, Gl.GL_FLOAT, 0, (IntPtr)Uvs);
                GameGl.Check("initializing vegetation stream vertex state");
            }
            catch { Dispose(); throw; }
            finally
            {
                bindVao(previousVao);
                Gl.glBindBuffer(Gl.GL_ARRAY_BUFFER, previousBuffer);
                Gl.glClientActiveTexture(clientUnit);
            }
        }

        private static T Load<T>(string entry) where T : class
        {
            IntPtr address = EyeTargets.SDL_GL_GetProcAddress(entry);
            if (address == IntPtr.Zero) throw new InvalidOperationException("Missing " + entry);
            return (T)(object)Marshal.GetDelegateForFunctionPointer(address, typeof(T));
        }

        internal void BeginPair()
        {
            EndPair();
            if (nextSlot < 0) return;
            int candidate = nextSlot;
            nextSlot = (nextSlot + 1) % Slots;
            IntPtr prior = retirement[candidate];
            if (prior != IntPtr.Zero)
            {
                int status = wait(prior, 0, 0);
                if (status != 0x911A && status != 0x911C) return; // Already signaled or satisfied.
                deleteFence(prior);
                retirement[candidate] = IntPtr.Zero;
            }
            slot = candidate;
            used = 0;
        }

        internal void EndPair()
        {
            if (slot < 0) return;
            if (used > 0)
            {
                if (used > PeakVertices) PeakVertices = used;
                retirement[slot] = fence(0x9117, 0);
                // A missing fence invalidates reuse. Fall back for the rest of this context.
                if (retirement[slot] == IntPtr.Zero) nextSlot = -1;
            }
            slot = -1;
        }

        internal unsafe bool TryDraw(IntPtr vertices, IntPtr colors, IntPtr uvs, int count)
        {
            if (slot < 0 || count <= 0 || count > VerticesPerSlot - used)
            {
                Fallbacks++;
                return false;
            }
            int first = slot * VerticesPerSlot + used;
            Copy(vertices, Positions + first * 12, count * 12);
            Copy(colors, Colors + first * 16, count * 16);
            Copy(uvs, Uvs + first * 8, count * 8);
            used += count;
            int previous;
            Gl.glGetIntegerv(VaoBinding, out previous);
            bindVao(vao);
            try { Gl.glDrawArrays(Gl.GL_QUADS, first, count); }
            finally { bindVao(previous); }
            Draws++;
            return true;
        }

        private unsafe void Copy(IntPtr source, int offset, int length)
        {
            Buffer.MemoryCopy((void*)source, (byte*)map + offset, length, length);
        }

        public void Dispose()
        {
            if (context != GameGl.CurrentContext()) return;
            foreach (IntPtr sync in retirement)
                if (sync != IntPtr.Zero) deleteFence(sync);
            if (vao != 0) deleteVao(1, ref vao);
            if (buffer != 0)
            {
                int previous;
                Gl.glGetIntegerv(BufferBinding, out previous);
                int name = buffer;
                if (map != IntPtr.Zero)
                {
                    Gl.glBindBuffer(Gl.GL_ARRAY_BUFFER, buffer);
                    Gl.glUnmapBuffer(Gl.GL_ARRAY_BUFFER);
                }
                Gl.glDeleteBuffers(1, ref buffer);
                Gl.glBindBuffer(Gl.GL_ARRAY_BUFFER, previous == name ? 0 : previous);
            }
            map = IntPtr.Zero;
            vao = buffer = 0;
        }
    }
}
