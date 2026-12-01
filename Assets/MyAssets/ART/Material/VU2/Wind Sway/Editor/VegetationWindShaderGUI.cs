using UnityEditor;
using UnityEngine;

/// <summary>
/// Material inspector for SIMPLE/Vegetation Wind Unlit.
///
/// ShaderLab has no way to attach a tooltip to a property, so every label here is
/// built as a GUIContent with its explanation attached and drawn through this GUI
/// instead. Hover any field in the material panel to read what it does.
///
/// It also reports which wind source is actually driving the material, because the
/// shader silently prefers the scene-wide globals over the per material values and
/// there is otherwise no way to tell from the inspector which set is in use.
/// </summary>
public class VegetationWindShaderGUI : ShaderGUI
{
    private static readonly GUIContent BaseMap = new GUIContent(
        "Base Map",
        "Leaf texture. Its alpha channel is what the cutout clips against, so a texture " +
        "with no alpha renders as a solid quad.");

    private static readonly GUIContent BaseColor = new GUIContent(
        "Base Color",
        "Tints the base map. Multiplied, so pure white leaves the texture untouched.");

    private static readonly GUIContent AlphaClip = new GUIContent(
        "Alpha Clip",
        "Discards pixels whose alpha falls under the cutoff, which is what gives a leaf " +
        "card its shape. Turning it off draws the full quad and is cheaper on the Quest " +
        "GPU, but only looks right on a texture that is opaque everywhere.");

    private static readonly GUIContent Cutoff = new GUIContent(
        "Alpha Cutoff",
        "Alpha under this value is thrown away. Lower keeps more of the leaf and softens " +
        "the edge; higher eats into the leaf and can leave it looking chewed. 0.5 matches " +
        "what the original Leaf_Gmelina_Seeding material used.");

    private static readonly GUIContent AlphaToMask = new GUIContent(
        "Alpha To Coverage",
        "Smooths the cutout edge using the MSAA samples the project already pays for " +
        "(URP-Performant runs 4x MSAA), so it is close to free here. Turn it off only if " +
        "edges come out wrong.");

    private static readonly GUIContent Cull = new GUIContent(
        "Cull",
        "Which side of each face is skipped. Off draws both sides, which is what flat leaf " +
        "cards need. Back is cheaper but makes leaves disappear when seen from behind.");

    private static readonly GUIContent WrapDiffuse = new GUIContent(
        "Wrap Diffuse",
        "Bends the light terminator around the mesh so a card facing away from the sun still " +
        "catches some light, roughly the way light bleeds through a thin leaf. 0 is plain " +
        "Lambert, which renders the back of every card black. Only on the lit variant.");

    private static readonly GUIContent WindStrength = new GUIContent(
        "Strength",
        "How far the tips travel, in metres, at full bend. 0.03 is three centimetres, about " +
        "right for a seedling. This is measured in world space, so the number means the same " +
        "thing whatever import scale the model came in at.");

    private static readonly GUIContent WindStiffnessHeight = new GUIContent(
        "Stiffness Height",
        "Height above the renderer pivot, in metres, where the bend reaches full strength. " +
        "Everything below bends less, so the base stays planted. Set it near the real height " +
        "of the plant: too high and nothing appears to move, too low and the whole mesh " +
        "slides instead of bending.");

    private static readonly GUIContent WindFlutter = new GUIContent(
        "Leaf Flutter",
        "Per vertex jitter layered over the main sway so the canopy does not move as one " +
        "rigid lump. Raise it for small loose leaves, lower it for broad stiff ones.");

    private static readonly GUIContent WindDirection = new GUIContent(
        "Direction (XZ)",
        "Horizontal wind direction in world space. Only X and Z are read, because the bend " +
        "is always horizontal; Y is ignored. It does not need to be normalised.");

    private static readonly GUIContent WindSpeed = new GUIContent(
        "Speed",
        "How fast the main sway oscillates. Higher reads as a stronger, more agitated wind.");

    private static readonly GUIContent WindGustSpeed = new GUIContent(
        "Gust Speed",
        "Speed of the slow swell layered over the sway. Keep it well under Speed, or the two " +
        "beat against each other and the motion starts to look mechanical.");

    private static readonly GUIContent WindGustAmount = new GUIContent(
        "Gust Amount",
        "How much that swell grows and shrinks the sway. 0 gives a perfectly even wind, which " +
        "loops visibly after a few seconds; higher makes it breathe.");

    private const string PhaseNote =
        "Each renderer takes its phase from its own world position, so two identical plants " +
        "standing apart never sway in lockstep. Nothing to set for that.";

    private const string GlobalsActive =
        "Driven by the scene wind globals. Something in the scene is writing " +
        "_GlobalWindParams, so the fallback values below are ignored while that keeps " +
        "happening. Strength, Stiffness Height and Leaf Flutter still apply per material.";

    private const string FallbackActive =
        "Driven by this material. Nothing is writing the _GlobalWindParams global, so the " +
        "fallback values below are what animates the mesh. This is the normal state in the " +
        "scene view and in any scene with no wind driver in it.";

    /// <summary>
    /// Draws one property, or nothing if this shader does not declare it. The lit
    /// and unlit variants share this inspector but not the same property list, so
    /// every lookup here has to be allowed to come back empty.
    /// </summary>
    private static void Draw(MaterialEditor materialEditor, MaterialProperty property, GUIContent label)
    {
        if (property != null)
        {
            materialEditor.ShaderProperty(property, label);
        }
    }

    public override void OnGUI(MaterialEditor materialEditor, MaterialProperty[] properties)
    {
        MaterialProperty baseMap = FindProperty("_BaseMap", properties, false);
        MaterialProperty baseColor = FindProperty("_BaseColor", properties, false);
        MaterialProperty alphaClip = FindProperty("_AlphaClip", properties, false);
        MaterialProperty cutoff = FindProperty("_Cutoff", properties, false);
        MaterialProperty alphaToMask = FindProperty("_AlphaToMask", properties, false);
        MaterialProperty cull = FindProperty("_Cull", properties, false);

        MaterialProperty wrapDiffuse = FindProperty("_WrapDiffuse", properties, false);

        MaterialProperty strength = FindProperty("_WindStrength", properties, false);
        MaterialProperty stiffness = FindProperty("_WindStiffnessHeight", properties, false);
        MaterialProperty flutter = FindProperty("_WindFlutter", properties, false);

        MaterialProperty direction = FindProperty("_WindDirection", properties, false);
        MaterialProperty speed = FindProperty("_WindSpeed", properties, false);
        MaterialProperty gustSpeed = FindProperty("_WindGustSpeed", properties, false);
        MaterialProperty gustAmount = FindProperty("_WindGustAmount", properties, false);

        EditorGUILayout.LabelField("Surface", EditorStyles.boldLabel);
        if (baseMap != null)
        {
            materialEditor.TexturePropertySingleLine(BaseMap, baseMap);
            materialEditor.TextureScaleOffsetProperty(baseMap);
        }
        Draw(materialEditor, baseColor, BaseColor);
        Draw(materialEditor, alphaClip, AlphaClip);

        // Cutoff and coverage only mean anything while clipping is on.
        using (new EditorGUI.DisabledScope(alphaClip != null && alphaClip.floatValue < 0.5f))
        {
            EditorGUI.indentLevel++;
            Draw(materialEditor, cutoff, Cutoff);
            Draw(materialEditor, alphaToMask, AlphaToMask);
            EditorGUI.indentLevel--;
        }

        Draw(materialEditor, cull, Cull);

        // Only the lit variant has anything to show here.
        if (wrapDiffuse != null)
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Lighting", EditorStyles.boldLabel);
            Draw(materialEditor, wrapDiffuse, WrapDiffuse);
        }

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Wind", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox(PhaseNote, MessageType.None);
        Draw(materialEditor, strength, WindStrength);
        Draw(materialEditor, stiffness, WindStiffnessHeight);
        Draw(materialEditor, flutter, WindFlutter);

        bool globalsDriving = Shader.GetGlobalVector("_GlobalWindParams").w > 0f;

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Fallback Wind", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox(globalsDriving ? GlobalsActive : FallbackActive,
                                globalsDriving ? MessageType.Warning : MessageType.Info);

        using (new EditorGUI.DisabledScope(globalsDriving))
        {
            Draw(materialEditor, direction, WindDirection);
            Draw(materialEditor, speed, WindSpeed);
            Draw(materialEditor, gustSpeed, WindGustSpeed);
            Draw(materialEditor, gustAmount, WindGustAmount);
        }

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Advanced", EditorStyles.boldLabel);
        materialEditor.RenderQueueField();
        materialEditor.EnableInstancingField();
        materialEditor.DoubleSidedGIField();
    }
}
