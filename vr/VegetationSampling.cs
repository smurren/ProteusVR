using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection.Emit;
using System.Text;
using HarmonyLib;
using ProteusVR.OpenVrProbe;
using Tao.OpenGl;
using Wuwei.Drawing;

namespace ProteusVR
{
    internal sealed class VegetationSampling
    {
        [ThreadStatic] private static VegetationSampling current;
        private StreamingBatches stream;
        private readonly int[,] draws = new int[2, 3];
        private int program, fogUniform, atlasUniform, eye, activeSamples, measuredSamples, lastFog, lastAtlas;
        private bool enabled, failed, report, drawing;
        private bool programBound;
        private int groupDepth;
        private IntPtr context;
        private static readonly Func<Blitter, int> MinFilter =
            TileBatchReplay.ReadField<Blitter, int>(AccessTools.Field(typeof(Blitter), "mGlMinFilter"));
        private static readonly Func<Blitter, int> MagFilter =
            TileBatchReplay.ReadField<Blitter, int>(AccessTools.Field(typeof(Blitter), "mGlMagFilter"));
        private static readonly Func<Blitter, bool> HasAlphaTest =
            TileBatchReplay.ReadField<Blitter, bool>(AccessTools.Field(typeof(Blitter), "mGlAlphaTest"));
        private static readonly Func<Blitter, bool> HasTexture =
            TileBatchReplay.ReadField<Blitter, bool>(AccessTools.Field(typeof(Blitter), "mGotTexture"));

        internal static void Install(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(Blitter), "Flush"),
                transpiler: new HarmonyMethod(typeof(VegetationSampling), "ScopeDraw"));
            // Stock Batcher.Flush only enumerates calls to Blitter.Flush. It emits no
            // drawing between them. Keep the shader bound only across that known scope.
            harmony.Patch(AccessTools.Method(typeof(Batcher), "Flush", Type.EmptyTypes),
                prefix: new HarmonyMethod(typeof(VegetationSampling), "BeginGroup"),
                finalizer: new HarmonyMethod(typeof(VegetationSampling), "EndGroup"));
        }

        private static IEnumerable<CodeInstruction> ScopeDraw(IEnumerable<CodeInstruction> code, ILGenerator generator)
        {
            var instructions = code.ToList();
            var parameters = AccessTools.Method(typeof(Blitter), "SetGLParms");
            var draw = AccessTools.Method(typeof(Gl), "glDrawArrays", new[] { typeof(int), typeof(int), typeof(int) });
            var end = AccessTools.Method(typeof(Gl), "glEnd", Type.EmptyTypes);
            var begin = AccessTools.Method(typeof(Gl), "glBegin", new[] { typeof(int) });
            int first = instructions.FindIndex(i => i.Calls(begin)) - 1;
            int last = instructions.FindIndex(i => i.Calls(end)) + 1;
            if (first < 0 || last <= first || instructions[first].opcode != OpCodes.Ldc_I4_7)
                throw new InvalidOperationException("Unexpected stock immediate quad loop.");
            Label skip = generator.DefineLabel();
            instructions[last].labels.Add(skip);
            var load = new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(instructions[first]).MoveBlocksFrom(instructions[first]);
            instructions.InsertRange(first, new[] { load, CodeInstruction.Call(typeof(VegetationSampling), "TryArrayBatch"),
                new CodeInstruction(OpCodes.Brtrue, skip) });
            int starts = 0, ends = 0;
            foreach (var ins in instructions)
            {
                yield return ins;
                if (ins.Calls(parameters))
                {
                    yield return new CodeInstruction(OpCodes.Ldarg_0);
                    yield return CodeInstruction.Call(typeof(VegetationSampling), "BeginBatch");
                    starts++;
                }
                else if (ins.Calls(draw) || ins.Calls(end))
                {
                    yield return CodeInstruction.Call(typeof(VegetationSampling), "EndBatch");
                    ends++;
                }
            }
            if (starts != 1 || ends != 2) throw new InvalidOperationException("Unexpected stock blitter draw sites.");
        }

        internal void Observe(bool gameplay, int samples, ProbeLog log)
        {
            if (!gameplay || enabled || failed)
                return;
            if (samples != 4)
            {
                failed = true;
                log.Write("Vegetation AA | stock fallback | requested sharp 4x, effective MSAA={0}", samples);
                return;
            }

            long started = Stopwatch.GetTimestamp();
            try
            {
                Prepare();
                stream = new StreamingBatches();
            }
            catch (Exception error)
            {
                Release();
                failed = true;
                log.Write("Vegetation AA | stock fallback | {0}", error.Message);
                return;
            }

            enabled = true;
            report = true;
            Array.Clear(draws, 0, draws.Length);
            measuredSamples = 0;
            log.Write("Vegetation AA | active at island entry | method=sharp sample mask | MSAA=4 | stream=True | setup={0:F2} ms",
                (Stopwatch.GetTimestamp() - started) * 1000.0 / Stopwatch.Frequency);
        }

        internal void BeginEye(int index, int samples)
        {
            eye = index;
            activeSamples = samples;
            current = samples == 4 && enabled ? this : null;
            if (current != null)
            {
                if (index == 0) stream.BeginPair();
                ArrayBatch.Stream = stream;
            }
        }
        internal void EndEye()
        {
            EndBatch();
            groupDepth = 0;
            Unbind();
            if (eye == 1 && ArrayBatch.Stream != null) ArrayBatch.Stream.EndPair();
            ArrayBatch.Stream = null;
            current = null;
        }

        internal void ReportPair(ProbeLog log)
        {
            if (!report || draws[0,0]+draws[0,1]+draws[0,2] == 0 || draws[1,0]+draws[1,1]+draws[1,2] == 0) return;
            report = false;
            log.Write("Vegetation AA | verified both eyes | method=sharp sample mask | framebuffer samples={0} | batches herbs/foliage/giant left={1}/{2}/{3} right={4}/{5}/{6}",
                measuredSamples,
                draws[0,0], draws[0,1], draws[0,2], draws[1,0], draws[1,1], draws[1,2]);
            if (stream != null)
                log.Write("Vegetation AA | stream draws={0} | client-array fallback draws={1}", stream.Draws, stream.Fallbacks);
        }

        internal void Release(ProbeLog log = null)
        {
            if (stream != null)
            {
                if (log != null)
                    log.Write("Vegetation AA | stream lifetime | draws={0} | fallback draws={1} | peak vertices per pair={2}",
                        stream.Draws, stream.Fallbacks, stream.PeakVertices);
                stream.Dispose();
                stream = null;
            }
            if (program != 0 && context == GameGl.CurrentContext()) Gl.glDeleteProgram(program);
            program = 0;
            context = IntPtr.Zero;
            enabled = false;
            failed = false;
            report = false;
        }

        private static int Atlas(string name)
        {
            if (name == null) return -1;
            int prefix = Math.Max(name.LastIndexOf('/'), name.LastIndexOf('\\')) + 1;
            if (Suffix(name, prefix, "herbs.png")) return 0;
            if (Suffix(name, prefix, "foliage.png")) return 1;
            if (Suffix(name, prefix, "foliageGiant.png")) return 2;
            return -1;
        }
        private static bool Suffix(string path, int prefix, string leaf)
        {
            return path.Length - prefix == leaf.Length &&
                string.Compare(path, prefix, leaf, 0, leaf.Length, StringComparison.OrdinalIgnoreCase) == 0;
        }

        private static void BeginBatch(Blitter blitter)
        {
            var state = current;
            if (state == null) return;
            if (blitter.TextureHandle == null) { state.Unbind(); return; }
            int atlas = Atlas(blitter.TextureHandle.filename);
            if (atlas < 0) { state.Unbind(); return; }
            if (MinFilter(blitter) != Gl.GL_NEAREST || MagFilter(blitter) != Gl.GL_NEAREST ||
                !Gl.glIsEnabled(Gl.GL_MULTISAMPLE)) { state.Unbind(); return; }
            // Flush has just called stock SetGLParms and bound the blitter's texture.
            if (!HasAlphaTest(blitter) || !HasTexture(blitter)) { state.Unbind(); return; }
            if (state.report && !state.ConfirmSamples()) { state.Unbind(); return; }
            int previous, unit;
            Gl.glGetIntegerv(Gl.GL_CURRENT_PROGRAM, out previous);
            Gl.glGetIntegerv(Gl.GL_ACTIVE_TEXTURE, out unit);
            if (state.programBound && previous != state.program) state.programBound = false;
            if ((!state.programBound && previous != 0) || unit != Gl.GL_TEXTURE0) { state.Unbind(); return; }
            state.drawing = true;
            int fog = 0;
            if (Gl.glIsEnabled(Gl.GL_FOG)) Gl.glGetIntegerv(Gl.GL_FOG_MODE, out fog);
            if (!state.programBound)
            {
                Gl.glUseProgram(state.program);
                state.programBound = true;
            }
            if (state.lastFog != fog)
            {
                Gl.glUniform1i(state.fogUniform, fog);
                state.lastFog = fog;
            }
            if (state.lastAtlas != atlas)
            {
                Gl.glUniform2f(state.atlasUniform, atlas == 1 ? 128 : 256, atlas == 1 ? 32 : atlas == 2 ? 128 : 0);
                state.lastAtlas = atlas;
            }
            if (state.report) state.Mark(atlas);
        }

        private void Mark(int atlas)
        {
            if (ConfirmSamples()) draws[eye, atlas]++;
        }

        private bool ConfirmSamples()
        {
            if (measuredSamples == 0) Gl.glGetIntegerv(Gl.GL_SAMPLES, out measuredSamples);
            return measuredSamples == activeSamples;
        }

        private static void EndBatch()
        {
            var state = current;
            if (state == null || !state.drawing) return;
            state.drawing = false;
            if (state.groupDepth == 0) state.Unbind();
        }

        private void Unbind()
        {
            if (!programBound) return;
            Gl.glUseProgram(0);
            programBound = false;
        }

        private static void BeginGroup(out VegetationSampling __state)
        {
            var state = current;
            __state = state;
            if (__state != null) __state.groupDepth++;
        }

        private static void EndGroup(VegetationSampling __state)
        {
            if (__state != null && --__state.groupDepth == 0) __state.Unbind();
        }

        private static bool TryArrayBatch(Blitter blitter)
        {
            var state = current;
            if (state == null || !state.drawing) return false;
            ArrayBatch.Draw(blitter);
            EndBatch();
            return true;
        }

        private void Prepare()
        {
            ArrayBatch.Prepare();
            context = GameGl.CurrentContext();
            const string version = "#version 400 compatibility\n";
            string vertexSource = version + VertexShader;
            string fragmentSource = version + FragmentInputs + Fog + SampleMask;
            int vertex = Compile(Gl.GL_VERTEX_SHADER, vertexSource), fragment = 0;
            try
            {
                fragment = Compile(Gl.GL_FRAGMENT_SHADER, fragmentSource);
                program = Gl.glCreateProgram();
                Gl.glAttachShader(program, vertex);
                Gl.glAttachShader(program, fragment);
                Gl.glLinkProgram(program);
                int status;
                Gl.glGetProgramiv(program, Gl.GL_LINK_STATUS, out status);
                if (status == 0)
                {
                    var message = new StringBuilder(4096);
                    Gl.glGetProgramInfoLog(program, message.Capacity, out status, message);
                    throw new InvalidOperationException(message.ToString());
                }
                fogUniform = Gl.glGetUniformLocation(program, "fogMode");
                atlasUniform = Gl.glGetUniformLocation(program, "atlasInfo");
                lastFog = lastAtlas = -1;
                GameGl.Check("creating the vegetation multisample program");
            }
            finally
            {
                Gl.glDeleteShader(vertex);
                if (fragment != 0) Gl.glDeleteShader(fragment);
            }
        }

        private static int Compile(int type, string source)
        {
            int shader = Gl.glCreateShader(type), status;
            Gl.glShaderSource(shader, 1, new[] { source }, IntPtr.Zero);
            Gl.glCompileShader(shader);
            Gl.glGetShaderiv(shader, Gl.GL_COMPILE_STATUS, out status);
            if (status != 0) return shader;
            var message = new StringBuilder(4096);
            Gl.glGetShaderInfoLog(shader, message.Capacity, out status, message);
            Gl.glDeleteShader(shader);
            throw new InvalidOperationException(message.ToString());
        }

        private const string VertexShader = @"
out vec2 atlasUv;
out vec4 tint;
out float eyeDepth;
void main() {
    gl_Position = ftransform();
    atlasUv = (gl_TextureMatrix[0] * gl_MultiTexCoord0).xy;
    tint = gl_Color;
    eyeDepth = abs((gl_ModelViewMatrix * gl_Vertex).z);
}";
        private const string FragmentInputs = @"
uniform sampler2D atlas;
uniform int fogMode;
in vec2 atlasUv;
in vec4 tint;
in float eyeDepth;";
        private const string Fog = @"
vec3 fogged(vec3 rgb, float depth) {
    float f = 1.0;
    if (fogMode == 9729) f = (gl_Fog.end - depth) * gl_Fog.scale;
    if (fogMode == 2048) f = exp(-gl_Fog.density * depth);
    if (fogMode == 2049) { float z = gl_Fog.density * depth; f = exp(-z*z); }
    return mix(gl_Fog.color.rgb, rgb, clamp(f,0.0,1.0));
}";
        private const string SampleMask = @"
uniform vec2 atlasInfo;
void main() {
    float size = atlasInfo.x;
    vec2 uv0 = interpolateAtSample(atlasUv, 0);
    vec2 uv1 = interpolateAtSample(atlasUv, 1);
    vec2 cell0 = floor(uv0 * size);
    vec2 cell1 = floor(uv1 * size);
    vec4 c0 = textureLod(atlas, uv0, 0.0);
    vec4 c1 = all(equal(cell0, cell1)) ? c0 : textureLod(atlas, uv1, 0.0);
    int mask = (c0.a > 0.5 ? 1 : 0) | (c1.a > 0.5 ? 2 : 0);
    vec4 color = c0.a > 0.5 ? c0 : c1;
    if (gl_NumSamples == 4) {
        vec2 uv2 = interpolateAtSample(atlasUv, 2);
        vec2 uv3 = interpolateAtSample(atlasUv, 3);
        vec2 cell2 = floor(uv2 * size);
        vec2 cell3 = floor(uv3 * size);
        vec4 c2 = all(equal(cell0, cell2)) ? c0 :
            all(equal(cell1, cell2)) ? c1 : textureLod(atlas, uv2, 0.0);
        vec4 c3 = all(equal(cell0, cell3)) ? c0 :
            all(equal(cell1, cell3)) ? c1 :
            all(equal(cell2, cell3)) ? c2 : textureLod(atlas, uv3, 0.0);
        if (mask == 0) color = c2.a > 0.5 ? c2 : c3;
        mask |= (c2.a > 0.5 ? 4 : 0) | (c3.a > 0.5 ? 8 : 0);
    }
    gl_SampleMask[0] = mask;
    // The stock alpha test still applies. Nearest covered RGB never uses hidden atlas color.
    gl_FragColor = vec4(fogged(color.rgb*tint.rgb, eyeDepth), color.a*tint.a);
}";
    }
}
