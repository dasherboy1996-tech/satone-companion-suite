using System.Collections.Generic;
using UnityEngine;

internal static class WhiteHosieryMaterial
{
    public static Texture2D CreateWeave()
    {
        const int size = 32;
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, true);
        texture.name = "White hosiery fine knit";
        texture.wrapMode = TextureWrapMode.Repeat;
        texture.filterMode = FilterMode.Trilinear;
        texture.anisoLevel = 4;
        var pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            float row = 2 * Mathf.PI * y / size;
            for (int x = 0; x < size; x++)
            {
                float column = 2 * Mathf.PI * x / size;
                float warp = .5f + .5f * Mathf.Cos(column * 2 + .39f * Mathf.Sin(row));
                float weft = .5f + .5f * Mathf.Cos(row * 2 + .25f * Mathf.Cos(column));
                byte shade = (byte)Mathf.RoundToInt(242 + 8 * warp + 5 * weft);
                pixels[y * size + x] = new Color32(shade, shade, shade, 255);
            }
        }
        texture.SetPixels32(pixels);
        texture.Apply(true, true);
        return texture;
    }

    public static void Apply(Mesh mesh, Material material, IList<Vector3> vertices, Texture2D weave)
    {
        var uv = new List<Vector2>(vertices.Count);
        foreach (var point in vertices)
            uv.Add(new Vector2((point.x + .18f * point.z) * 26, (point.y + .75f * point.z) * 30));
        mesh.SetUVs(0, uv);
        var white = new Color(.985f, .988f, .995f);
        if (material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap", weave);
        else material.mainTexture = weave;
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", white);
        else material.color = white;
        if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", .24f);
        if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", 0f);
        if (material.HasProperty("_EmissionColor"))
        {
            material.EnableKeyword("_EMISSION");
            material.SetColor("_EmissionColor", new Color(.10f, .10f, .105f));
        }
    }
}
