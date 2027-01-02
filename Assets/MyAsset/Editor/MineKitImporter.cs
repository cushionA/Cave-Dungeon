using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEngine;

namespace Game.Editor
{
    // メッシュはインポート時に組み立て、シーンから通常のアセットとして共有する。
    [ScriptedImporter(4, "minekit")]
    public sealed partial class MineKitImporter : ScriptedImporter
    {
        [Serializable]
        private class Palette
        {
            public string slate, limestone, guild, hostile, lamp, ore, gilt, iron, bone;
        }

        public override void OnImportAsset(AssetImportContext ctx)
        {
            Palette palette = JsonUtility.FromJson<Palette>(File.ReadAllText(ctx.assetPath));
            string path = Path.ChangeExtension(ctx.assetPath, "shader");
            ctx.DependsOnArtifact(path);
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
            if (shader == null) { ctx.LogImportError("坑道用のシェーダーが見つかりません。"); return; }
            Builder kit = new Builder(ctx, palette);
            ctx.SetMainObject(Surface("Galleries", 0, Color.white));
            Surface("Figure", 1, Color.white);
            Surface("Ashlar", 2, kit.stone);
            Surface("Paving", 3, kit.stone);
            Surface("Bridge", 4, kit.gilt);
            Surface("Mail", 1, kit.stone);
            Surface("Brass", 1, kit.gilt);
            Surface("Foe", 1, kit.red);
            Surface("Embers", 5, kit.flame);
            Surface("Aquamarine", 5, kit.crystal);
            Surface("Blue", 1, kit.teal);
            Surface("Inlay", 0, kit.gilt);
            Surface("Slate", 0, kit.rock);
            Surface("Turning wheel", 6, Color.white);
            Surface("Waymark", 7, Color.white);
            kit.Cast();
            kit.Halls();
            kit.Journeys();

            Material Surface(string label, int treatment, Color color)
            {
                Material mat = new Material(shader) { name = label };
                mat.SetVector("_Pigment", color);
                mat.SetFloat("_Finish", treatment);
                ctx.AddObjectToAsset(label, mat);
                return mat;
            }
        }

        private sealed partial class Builder
        {
            private readonly AssetImportContext _context;
            internal readonly Color rock, stone, teal, red, flame, crystal, gilt, dark, ivory;
            private readonly List<Vector3> _vertices = new();
            private readonly List<Color32> _colors = new();
            private readonly List<int> _faces = new();

            internal Builder(AssetImportContext context, Palette p)
            {
                _context = context;
                rock = Paint(p.slate);
                stone = Paint(p.limestone);
                teal = Paint(p.guild);
                red = Paint(p.hostile);
                flame = Paint(p.lamp, true);
                crystal = Paint(p.ore, true);
                gilt = Paint(p.gilt);
                dark = Paint(p.iron);
                ivory = Paint(p.bone);
            }

            // 頂点色のアルファ0は自発光。発光の目印は陰に入っても色を保つ。
            private static Color Paint(string rgb, bool lit = false)
            {
                if (!ColorUtility.TryParseHtmlString("#" + rgb, out Color c)) { throw new FormatException(rgb); }
                c.a = lit ? 0 : 1;
                return c;
            }

            private void Finish(string name, Vector3 center = default, Vector3 scale = default)
            {
                if (scale != default)
                {
                    for (int i = 0; i < _vertices.Count; ++i)
                    {
                        Vector3 d = _vertices[i] - center;
                        _vertices[i] = new Vector3(d.x / scale.x, d.y / scale.y, d.z / scale.z);
                    }
                }
                Mesh mesh = new Mesh { name = name };
                if (_vertices.Count > 65535) { mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32; }
                mesh.SetVertices(_vertices);
                mesh.SetColors(_colors);
                mesh.SetTriangles(_faces, 0);
                mesh.RecalculateNormals();
                _context.AddObjectToAsset(name, mesh);
                _vertices.Clear();
                _colors.Clear();
                _faces.Clear();
            }

            private void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color paint)
            {
                int i = _vertices.Count;
                _vertices.Add(a); _vertices.Add(b); _vertices.Add(c); _vertices.Add(d);
                for (int n = 0; n < 4; ++n) { _colors.Add(paint); }
                _faces.Add(i); _faces.Add(i + 1); _faces.Add(i + 2);
                _faces.Add(i); _faces.Add(i + 2); _faces.Add(i + 3);
            }

            private void Block(Vector3 p, float width, float height, float depth, Color c, float tilt = 0, float yaw = 0)
            {
                Quaternion q = Quaternion.Euler(0, yaw, tilt);
                Vector3 x = q * Vector3.right * (width * .5f);
                Vector3 y = q * Vector3.up * (height * .5f);
                Vector3 z = q * Vector3.forward * (depth * .5f);
                Pair(x, y, z);
                Pair(y, z, x);
                Pair(z, x, y);

                void Pair(Vector3 u, Vector3 v, Vector3 w)
                {
                    Quad(p + w - u - v, p + w + u - v, p + w + u + v, p + w - u + v, c);
                    Quad(p - w + u - v, p - w - u - v, p - w - u + v, p - w + u + v, c);
                }
            }

            // 回転体を積層し、鎧、布、円柱の断面を同じ指定で作る。
            private void Tier(Vector3 p, float lower, float upper, float height, Color c,
                float depth = 1, int sides = 10, float lean = 0)
            {
                Vector3 top = p + new Vector3(lean, height, 0);
                for (int i = 0; i < sides; ++i)
                {
                    Vector3 a = Rim(i), b = Rim(i + 1);
                    Quad(p + lower * a, p + lower * b, top + upper * b, top + upper * a, c);
                    Quad(top, top + upper * a, top + upper * b, top, c);
                    Quad(p, p + lower * b, p + lower * a, p, c);
                }

                Vector3 Rim(int n)
                {
                    float t = (n - .5f) * (2f * Mathf.PI / sides);
                    return new Vector3(Mathf.Sin(t), 0, Mathf.Cos(t) * depth);
                }
            }
        }
    }
}
