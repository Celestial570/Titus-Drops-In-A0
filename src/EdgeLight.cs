using UnityEngine;

namespace TitusDropsIn
{
    /// <summary>
    /// An edge of light around everything of ours, stronger the darker the stage. The armour and hides of Space Marine 2 and Dawn of War II are painted
    /// dark for a world lit from many sides; under one weak moon (Rallypoint Delta, Siren's Call by night) they were black shapes. This is the game's own
    /// character shader's fresnel light, tinted by what it falls on, and set by the stage's sky and sun: a daylit stage keeps next to none.
    /// </summary>
    static class EdgeLight
    {
        public static float Boost { get; private set; } = 0.8f;
        const float Power = 4f, Most = 3.2f, Least = 0.2f;
        static float next;

        /// <summary>A material of ours, as it is made. share: how much of the light it takes (1 for a Space Marine's dark plate; bone, hide and paint
        /// that is bright already far less, or they glow). It goes with the material's copies.</summary>
        public static void On(Material m, float share)
        {
            if (!m.HasProperty("_FresnelBoost")) return;
            m.SetOverrideTag("EdgeShare", share.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
            m.EnableKeyword("FRESNEL_EMISSION"); m.SetFloat("_FEON", 1f);
            m.SetTexture("_FresnelRamp", Texture2D.whiteTexture); m.SetFloat("_FresnelPower", Power); m.SetFloat("_FresnelBoost", Boost * share);
        }

        /// <summary>How much light falls here: the sky's, and half the sun's (it lights one side).</summary>
        public static float Light()
        {
            float light = RenderSettings.ambientLight.grayscale * (RenderSettings.ambientMode == UnityEngine.Rendering.AmbientMode.Skybox ? RenderSettings.ambientIntensity : 1f);
            var sun = RenderSettings.sun;
            if (!sun) foreach (var l in Object.FindObjectsOfType<Light>()) if (l.type == LightType.Directional && l.isActiveAndEnabled && (!sun || l.intensity > sun.intensity)) sun = l;
            return light + (sun && sun.isActiveAndEnabled ? sun.color.grayscale * sun.intensity * 0.5f : 0f);
        }

        /// <summary>Every couple of seconds: another stage, or its weather has turned.</summary>
        public static void Tick()
        {
            if (Time.unscaledTime < next || !Sm2Model.Template) return;
            next = Time.unscaledTime + 2f;
            float want = Mathf.Clamp(Most * Mathf.Exp((0.3f - Light()) * 2.9f), Least, Most);
            if (Mathf.Abs(want - Boost) < 0.15f) return;
            Boost = want;
            // (all of them: weapons, armour choices and skins copy the first ones made)
            foreach (var m in Resources.FindObjectsOfTypeAll<Material>())
                if (m && m.shader == Sm2Model.Template.shader && m.IsKeywordEnabled("FRESNEL_EMISSION") && (m.name.StartsWith("SM2_") || m.name.StartsWith("DOW2_"))) m.SetFloat("_FresnelBoost", want * ShareOf(m));
        }
        /// <summary>The share for armour of this paint: the darker, the more.</summary>
        public static float For(Color paint) => Mathf.Clamp(1.1f - paint.grayscale * 1.2f, 0.4f, 1f);
        public static float ShareOf(Material m) => float.TryParse(m.GetTag("EdgeShare", false, "1"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float s) ? s : 1f;
    }
}
