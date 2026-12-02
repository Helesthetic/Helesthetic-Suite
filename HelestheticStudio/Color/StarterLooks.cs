using System.Numerics;

namespace HelestheticStudio;

public sealed class StarterLookRecipe
{
    public string CameraId { get; init; } = string.Empty;
    public string Brand { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;

    // Primary & Tone
    public float Temp { get; init; }
    public float Tint { get; init; }
    public float Exposure { get; init; }
    public float Contrast { get; init; }
    public float Highlights { get; init; }
    public float Shadows { get; init; }
    public float Whites { get; init; }
    public float Blacks { get; init; }
    public float Clarity { get; init; }

    // Color & Wheels
    public float Vibrance { get; init; }
    public float Saturation { get; init; }
    public float WheelsStrength { get; init; } = 0.35f;
    public Vector3 Lift { get; init; } = new(0.5f, 0.5f, 0.5f);
    public Vector3 Gamma { get; init; } = new(0.5f, 0.5f, 0.5f);
    public Vector3 Gain { get; init; } = new(0.5f, 0.5f, 0.5f);

    // Master & RGB Curve parameters
    public float CurveContrast { get; init; }
    public float CurveGamma { get; init; }
    public float CurveBlackFade { get; init; }
    public float CurveWhiteRoll { get; init; }
    public Vector3 RedRgb { get; init; } = Vector3.Zero;   // (Shadows, Midtones, Highlights)
    public Vector3 GreenRgb { get; init; } = Vector3.Zero;
    public Vector3 BlueRgb { get; init; } = Vector3.Zero;

    // Finish
    public int TonemapMode { get; init; } = 0;
    public float TonemapBlend { get; init; } = 0.0f;
    public float SoftLightOpacity { get; init; } = 0.0f;

    public ColorGradingSnapshot BuildSnapshot(CameraCatalog catalog)
    {
        var cam = catalog.GetById(CameraId);
        var snap = new ColorGradingSnapshot
        {
            ActiveStarterLook = $"[{Brand}] {Name}",
            MasterStrength = 1.0f,
            CameraProfileId = cam.Id,
            Camera = cam.Clone(),
            ProfileStrength = cam.DefaultStrength,
            Optics = OpticsPresetCatalog.GetDefaultForCamera(cam.Id),

            Temperature = Temp,
            Tint = Tint,
            Exposure = Exposure,
            Contrast = Contrast,
            Highlights = Highlights,
            Shadows = Shadows,
            Whites = Whites,
            Blacks = Blacks,
            Clarity = Clarity,

            Vibrance = Vibrance,
            Saturation = Saturation,
            WheelsStrength = WheelsStrength,
            LiftColor = Lift,
            GammaColor = Gamma,
            GainColor = Gain,

            CurveMode = 2,
            MasterBlendMode = 2,
            MasterCurve = HasMasterCurve()
                ? SplineMath.CreateParametricMaster(CurveContrast, CurveGamma, CurveBlackFade, CurveWhiteRoll)
                : SplineMath.CreateIdentityPoints(),
            RedCurve = RedRgb != Vector3.Zero
                ? SplineMath.CreateParametricRgb(RedRgb.X, RedRgb.Y, RedRgb.Z)
                : SplineMath.CreateIdentityPoints(),
            GreenCurve = GreenRgb != Vector3.Zero
                ? SplineMath.CreateParametricRgb(GreenRgb.X, GreenRgb.Y, GreenRgb.Z)
                : SplineMath.CreateIdentityPoints(),
            BlueCurve = BlueRgb != Vector3.Zero
                ? SplineMath.CreateParametricRgb(BlueRgb.X, BlueRgb.Y, BlueRgb.Z)
                : SplineMath.CreateIdentityPoints(),

            TonemapMode = TonemapMode,
            TonemapBlend = TonemapBlend,
            SoftLightOpacity = SoftLightOpacity,
            SoftLightShadowProtect = 0.25f,
            SoftLightHighlightProtect = 0.25f,
            EnableDithering = true,
        };

        return snap;
    }

    private bool HasMasterCurve() =>
        MathF.Abs(CurveContrast) > 1e-4f || MathF.Abs(CurveGamma) > 1e-4f ||
        MathF.Abs(CurveBlackFade) > 1e-4f || MathF.Abs(CurveWhiteRoll) > 1e-4f;
}

public static class StarterLooks
{
    public static readonly string[] BrandOrder =
    [
        "Hasselblad", "Leica", "Sony", "Fujifilm", "Canon", "Nikon", "Kodak"
    ];

    public static readonly IReadOnlyList<StarterLookRecipe> All =
    [
        // ====================================================================
        //  HASSELBLAD (3)
        // ====================================================================
        new()
        {
            CameraId = "hasselblad_x2d_portrait", Brand = "Hasselblad",
            Name = "X2D Studio Portrait 90mm",
            Description = "True-to-life 16-bit HNCS skin tones, luminous highlight roll-off, and clean studio clarity.",
            Temp = 0.015f, Exposure = 0.04f, Clarity = 0.24f, Vibrance = 0.08f,
            CurveContrast = 0.10f, CurveGamma = 0.03f, CurveBlackFade = 0.02f, CurveWhiteRoll = -0.05f,
            RedRgb = new(0.00f, 0.00f, 0.03f), BlueRgb = new(0.02f, 0.00f, 0.00f),
        },
        new()
        {
            CameraId = "hasselblad_x2d_landscape", Brand = "Hasselblad",
            Name = "X2D Landscape & Architectural 38mm",
            Description = "Deep Nordic cerulean skies, rich foliage density, and crisp architectural edge clarity.",
            Exposure = 0.02f, Highlights = -0.10f, Shadows = 0.08f, Clarity = 0.30f, Vibrance = 0.12f,
            CurveContrast = 0.18f, CurveGamma = 0.00f, CurveBlackFade = 0.00f, CurveWhiteRoll = -0.06f,
            SoftLightOpacity = 0.10f,
        },
        new()
        {
            CameraId = "hasselblad_x2d_golden", Brand = "Hasselblad",
            Name = "X2D Golden Hour Editorial",
            Description = "Warm medium-format late-afternoon sunlight with silky golden highlights and editorial depth.",
            Temp = 0.09f, Tint = 0.01f, Exposure = 0.03f, Highlights = -0.08f, Clarity = 0.20f, Vibrance = 0.10f,
            CurveContrast = 0.14f, CurveGamma = 0.04f, CurveBlackFade = 0.03f, CurveWhiteRoll = -0.06f,
            RedRgb = new(0.00f, 0.03f, 0.06f), BlueRgb = new(0.03f, -0.02f, -0.06f),
        },

        // ====================================================================
        //  LEICA (7)
        // ====================================================================
        new()
        {
            CameraId = "leica_m11_standard", Brand = "Leica",
            Name = "M11 Summilux 35 (Natural Street)",
            Description = "Balanced Maestro IV color science with signature Leica reds and subtle 3D street pop.",
            Clarity = 0.22f, Vibrance = 0.06f,
            CurveContrast = 0.16f, CurveGamma = 0.01f, CurveBlackFade = 0.01f, CurveWhiteRoll = -0.04f,
        },
        new()
        {
            CameraId = "leica_noctilux_classic", Brand = "Leica",
            Name = "Noctilux 50 Classic Analog",
            Description = "Warm golden analog highlights, subtle cool shadows, dreamy Noctilux halation, and rich contrast.",
            Temp = 0.05f, Clarity = 0.18f,
            CurveContrast = 0.22f, CurveGamma = 0.02f, CurveBlackFade = 0.08f, CurveWhiteRoll = -0.08f,
            RedRgb = new(-0.03f, 0.03f, 0.05f), BlueRgb = new(0.06f, -0.03f, -0.08f),
        },
        new()
        {
            CameraId = "leica_sl3_contemporary", Brand = "Leica",
            Name = "SL3 Contemporary Editorial",
            Description = "Restrained modern fashion editorial look with crisp micro-contrast and subtle matte blacks.",
            Temp = -0.02f, Highlights = -0.06f, Clarity = 0.26f, Saturation = -0.06f,
            CurveContrast = 0.18f, CurveGamma = 0.00f, CurveBlackFade = 0.06f, CurveWhiteRoll = -0.05f,
            BlueRgb = new(0.04f, 0.00f, -0.02f),
        },
        new()
        {
            CameraId = "leica_q3_vivid", Brand = "Leica",
            Name = "Q3 Vivid Reportage",
            Description = "Punchy street & travel reportage with bold primaries and energetic Summilux contrast.",
            Temp = 0.02f, Clarity = 0.28f, Vibrance = 0.14f,
            CurveContrast = 0.24f, CurveGamma = 0.02f, CurveBlackFade = 0.00f, CurveWhiteRoll = -0.04f,
            SoftLightOpacity = 0.14f,
        },
        new()
        {
            CameraId = "leica_eternal_soft", Brand = "Leica",
            Name = "Eternal Soft Cinematic",
            Description = "Dreamy, low-contrast pastel cinema with lifted shadows and soft highlight feathering.",
            Temp = 0.04f, Highlights = -0.14f, Shadows = 0.14f, Clarity = 0.06f, Saturation = -0.08f,
            CurveContrast = 0.06f, CurveGamma = 0.05f, CurveBlackFade = 0.14f, CurveWhiteRoll = -0.12f,
            TonemapMode = 4, TonemapBlend = 0.35f,
        },
        new()
        {
            CameraId = "leica_brass_vintage", Brand = "Leica",
            Name = "Brass Warm Vintage",
            Description = "Nostalgic rangefinder patina with warm amber highlights, muted colors, and vintage vignette.",
            Temp = 0.12f, Tint = 0.02f, Clarity = 0.20f, Saturation = -0.10f,
            CurveContrast = 0.20f, CurveGamma = 0.01f, CurveBlackFade = 0.07f, CurveWhiteRoll = -0.09f,
            RedRgb = new(0.02f, 0.04f, 0.08f), BlueRgb = new(-0.02f, -0.05f, -0.12f),
        },
        new()
        {
            CameraId = "leica_m11_monochrom", Brand = "Leica",
            Name = "M11 Monochrom Fine Art B&W",
            Description = "Sculptural fine-art silver-gelatin monochrome with deep tonal blacks and crisp luminous highlights.",
            Highlights = -0.05f, Shadows = 0.05f, Clarity = 0.32f,
            CurveContrast = 0.32f, CurveGamma = 0.00f, CurveBlackFade = 0.02f, CurveWhiteRoll = -0.04f,
            SoftLightOpacity = 0.12f,
        },

        // ====================================================================
        //  SONY (6)
        // ====================================================================
        new()
        {
            CameraId = "sony_pp11_scinetone", Brand = "Sony",
            Name = "PP11 S-Cinetone 85mm GM",
            Description = "Creamy Sony S-Cinetone peach skin, clean azure sky, and cinema highlight protection.",
            Temp = 0.02f, Clarity = 0.16f, Vibrance = 0.08f,
            CurveContrast = 0.18f, CurveGamma = 0.01f, CurveBlackFade = 0.03f, CurveWhiteRoll = -0.06f,
        },
        new()
        {
            CameraId = "sony_pp4_classic", Brand = "Sony",
            Name = "PP4 Classic Alpha 50mm GM",
            Description = "Crisp modern digital punch for clean portraits, outfits, and commercial editorial looks.",
            Exposure = 0.03f, Clarity = 0.24f, Vibrance = 0.10f,
            CurveContrast = 0.20f, CurveGamma = 0.03f, CurveBlackFade = 0.00f, CurveWhiteRoll = -0.04f,
            SoftLightOpacity = 0.08f,
        },
        new()
        {
            CameraId = "sony_pp8_slog3", Brand = "Sony",
            Name = "FX3 S-Log3 Cinema Rec.709",
            Description = "Wide-latitude clean cinema grading with silky highlight roll-off and neutral shadow detail.",
            Highlights = -0.12f, Shadows = 0.10f, Clarity = 0.16f, Vibrance = 0.06f,
            CurveContrast = 0.22f, CurveGamma = 0.00f, CurveBlackFade = 0.05f, CurveWhiteRoll = -0.08f,
            TonemapMode = 1, TonemapBlend = 0.35f,
        },
        new()
        {
            CameraId = "sony_creative_fl", Brand = "Sony",
            Name = "Creative Look FL (Moody Film)",
            Description = "Moody emerald-teal film atmosphere with restrained highlights and deep matte contrast.",
            Temp = -0.03f, Highlights = -0.08f, Clarity = 0.22f, Saturation = -0.04f,
            CurveContrast = 0.24f, CurveGamma = -0.02f, CurveBlackFade = 0.08f, CurveWhiteRoll = -0.08f,
            RedRgb = new(-0.04f, 0.02f, 0.04f), BlueRgb = new(0.06f, -0.02f, -0.06f),
        },
        new()
        {
            CameraId = "sony_venice2_cinealta", Brand = "Sony",
            Name = "VENICE 2 CineAlta Anamorphic",
            Description = "Flagship Hollywood cinema look with rich filmic reds, subtle teal shadows, and optical halation.",
            Highlights = -0.10f, Shadows = 0.06f, Clarity = 0.18f, Vibrance = 0.08f,
            CurveContrast = 0.26f, CurveGamma = -0.01f, CurveBlackFade = 0.04f, CurveWhiteRoll = -0.08f,
            RedRgb = new(-0.06f, 0.03f, 0.08f), BlueRgb = new(0.08f, -0.02f, -0.10f),
            TonemapMode = 1, TonemapBlend = 0.40f,
        },
        new()
        {
            CameraId = "sony_neutral_commercial", Brand = "Sony",
            Name = "FX6 Commercial Clean Studio",
            Description = "Bright, crisp, and color-accurate commercial look ideal for studio portraits and clean gameplay.",
            Exposure = 0.05f, Clarity = 0.22f, Vibrance = 0.06f,
            CurveContrast = 0.14f, CurveGamma = 0.04f, CurveBlackFade = 0.00f, CurveWhiteRoll = -0.03f,
        },

        // ====================================================================
        //  FUJIFILM (6)
        // ====================================================================
        new()
        {
            CameraId = "fujifilm_provia", Brand = "Fujifilm",
            Name = "Provia Everyday Natural",
            Description = "Clean, versatile Fujifilm standard look for everyday gameplay and natural daylight GPose.",
            Clarity = 0.18f, Vibrance = 0.08f,
            CurveContrast = 0.14f, CurveGamma = 0.02f, CurveBlackFade = 0.01f, CurveWhiteRoll = -0.04f,
        },
        new()
        {
            CameraId = "fujifilm_velvia", Brand = "Fujifilm",
            Name = "Velvia Vivid Slide Landscape",
            Description = "Iconic landscape slide film with lush emerald foliage, deep cobalt skies, and punchy contrast.",
            Highlights = -0.08f, Clarity = 0.26f, Vibrance = 0.16f,
            CurveContrast = 0.24f, CurveGamma = 0.00f, CurveBlackFade = 0.00f, CurveWhiteRoll = -0.04f,
            SoftLightOpacity = 0.12f,
        },
        new()
        {
            CameraId = "fujifilm_classic_chrome", Brand = "Fujifilm",
            Name = "Classic Chrome Documentary",
            Description = "Editorial documentary favorite: muted cyan skies, earthy greens, cool shadows, and Color Chrome depth.",
            Temp = 0.02f, Highlights = -0.10f, Clarity = 0.20f, Saturation = -0.05f,
            CurveContrast = 0.20f, CurveGamma = 0.00f, CurveBlackFade = 0.06f, CurveWhiteRoll = -0.07f,
            RedRgb = new(-0.02f, 0.02f, 0.04f), BlueRgb = new(0.05f, -0.02f, -0.06f),
        },
        new()
        {
            CameraId = "fujifilm_classic_neg", Brand = "Fujifilm",
            Name = "Classic Negative Nostalgia",
            Description = "Beloved Superia analog film character: warm nostalgic skin, emerald shadows, and bold filmic contrast.",
            Temp = 0.04f, Highlights = -0.06f, Clarity = 0.20f,
            CurveContrast = 0.24f, CurveGamma = 0.01f, CurveBlackFade = 0.06f, CurveWhiteRoll = -0.08f,
            RedRgb = new(-0.04f, 0.04f, 0.06f), GreenRgb = new(0.03f, 0.00f, -0.02f), BlueRgb = new(0.05f, -0.03f, -0.08f),
        },
        new()
        {
            CameraId = "fujifilm_eterna", Brand = "Fujifilm",
            Name = "Eterna Soft Cinema",
            Description = "Gentle low-contrast Japanese cinema film with lifted matte shadows and silky highlights.",
            Highlights = -0.16f, Shadows = 0.14f, Clarity = 0.08f, Saturation = -0.08f,
            CurveContrast = 0.08f, CurveGamma = 0.03f, CurveBlackFade = 0.14f, CurveWhiteRoll = -0.12f,
            TonemapMode = 4, TonemapBlend = 0.30f,
        },
        new()
        {
            CameraId = "fujifilm_acros", Brand = "Fujifilm",
            Name = "Acros Fine Art B&W",
            Description = "Silky Fujifilm Acros monochrome with luminous skin midtones, fine micro-contrast, and smooth roll-off.",
            Shadows = 0.06f, Clarity = 0.28f,
            CurveContrast = 0.28f, CurveGamma = 0.02f, CurveBlackFade = 0.04f, CurveWhiteRoll = -0.06f,
        },

        // ====================================================================
        //  CANON (3)
        // ====================================================================
        new()
        {
            CameraId = "canon_eos_portrait", Brand = "Canon",
            Name = "EOS R5 Warm Portrait",
            Description = "Signature Canon warm healthy peach skin tones, airy highlights, and flattering soft contrast.",
            Temp = 0.03f, Exposure = 0.05f, Highlights = -0.06f, Shadows = 0.08f, Clarity = 0.14f, Vibrance = 0.08f,
            CurveContrast = 0.12f, CurveGamma = 0.04f, CurveBlackFade = 0.02f, CurveWhiteRoll = -0.05f,
        },
        new()
        {
            CameraId = "canon_eos_standard", Brand = "Canon",
            Name = "EOS R5 Natural Vivid",
            Description = "Bright, welcoming everyday Canon color science with crisp clarity and vibrant natural tones.",
            Temp = 0.02f, Exposure = 0.03f, Clarity = 0.20f, Vibrance = 0.12f,
            CurveContrast = 0.16f, CurveGamma = 0.02f, CurveBlackFade = 0.00f, CurveWhiteRoll = -0.04f,
            SoftLightOpacity = 0.08f,
        },
        new()
        {
            CameraId = "canon_clog3_cinema", Brand = "Canon",
            Name = "Cinema EOS C-Log3 Commercial",
            Description = "Warm modern cinema look with Canon skin science and wide-latitude AgX highlight protection.",
            Temp = 0.02f, Highlights = -0.12f, Shadows = 0.10f, Clarity = 0.16f, Vibrance = 0.06f,
            CurveContrast = 0.20f, CurveGamma = 0.01f, CurveBlackFade = 0.05f, CurveWhiteRoll = -0.07f,
            TonemapMode = 1, TonemapBlend = 0.35f,
        },

        // ====================================================================
        //  NIKON (4)
        // ====================================================================
        new()
        {
            CameraId = "nikon_expeed_neutral", Brand = "Nikon",
            Name = "Z9 EXPEED True Neutral",
            Description = "Pure, honest optical accuracy with crisp foliage greens, true blues, and zero artificial color cast.",
            Clarity = 0.22f, Vibrance = 0.06f,
            CurveContrast = 0.14f, CurveGamma = 0.01f, CurveBlackFade = 0.00f, CurveWhiteRoll = -0.04f,
        },
        new()
        {
            CameraId = "nikon_rich_tone_portrait", Brand = "Nikon",
            Name = "Z8 Rich Tone Portrait",
            Description = "Luminous Nikon Z-series portrait look with smooth highlight detail and delicate skin warmth.",
            Temp = 0.02f, Exposure = 0.04f, Highlights = -0.08f, Shadows = 0.08f, Clarity = 0.16f, Vibrance = 0.08f,
            CurveContrast = 0.12f, CurveGamma = 0.04f, CurveBlackFade = 0.02f, CurveWhiteRoll = -0.06f,
        },
        new()
        {
            CameraId = "nikon_vivid_landscape", Brand = "Nikon",
            Name = "Z9 Vivid S-Line Landscape",
            Description = "Razor-sharp outdoor clarity, rich sky & foliage separation, and punchy modern landscape contrast.",
            Highlights = -0.08f, Clarity = 0.30f, Vibrance = 0.14f,
            CurveContrast = 0.22f, CurveGamma = 0.00f, CurveBlackFade = 0.00f, CurveWhiteRoll = -0.04f,
            SoftLightOpacity = 0.12f,
        },
        new()
        {
            CameraId = "nikon_deep_tone_mono", Brand = "Nikon",
            Name = "Deep Tone Monochrome B&W",
            Description = "Dramatic dark-midtone monochrome with deep velvet shadows and luminous sculpted highlights.",
            Shadows = -0.08f, Clarity = 0.34f,
            CurveContrast = 0.34f, CurveGamma = -0.04f, CurveBlackFade = -0.02f, CurveWhiteRoll = -0.03f,
            SoftLightOpacity = 0.14f,
        },

        // ====================================================================
        //  KODAK / FILM STOCKS (4)
        // ====================================================================
        new()
        {
            CameraId = "kodak_portra_400", Brand = "Kodak",
            Name = "Portra 400 Pastel Portrait",
            Description = "Airy warm daylight portrait negative with creamy skin, pastel greens, and soft lifted shadows.",
            Temp = 0.05f, Exposure = 0.06f, Highlights = -0.10f, Shadows = 0.12f, Clarity = 0.10f, Vibrance = 0.06f,
            CurveContrast = 0.14f, CurveGamma = 0.05f, CurveBlackFade = 0.08f, CurveWhiteRoll = -0.09f,
            RedRgb = new(0.00f, 0.02f, 0.04f), BlueRgb = new(0.02f, -0.02f, -0.05f),
        },
        new()
        {
            CameraId = "kodak_gold_200", Brand = "Kodak",
            Name = "Gold 200 Golden Sun",
            Description = "Warm nostalgic golden afternoon film with glowing amber highlights and charming analog saturation.",
            Temp = 0.11f, Exposure = 0.04f, Highlights = -0.08f, Clarity = 0.16f, Vibrance = 0.10f,
            CurveContrast = 0.18f, CurveGamma = 0.03f, CurveBlackFade = 0.06f, CurveWhiteRoll = -0.07f,
            RedRgb = new(0.00f, 0.04f, 0.07f), BlueRgb = new(0.02f, -0.04f, -0.10f),
        },
        new()
        {
            CameraId = "kodak_cinestill_800t", Brand = "Kodak",
            Name = "CineStill 800T Night & Neon",
            Description = "Nighttime tungsten cinema film: deep cyan-blue shadows, vibrant neons, and glowing red-orange halation!",
            Temp = -0.08f, Tint = 0.02f, Highlights = -0.06f, Clarity = 0.20f, Vibrance = 0.12f,
            CurveContrast = 0.26f, CurveGamma = -0.02f, CurveBlackFade = 0.04f, CurveWhiteRoll = -0.06f,
            RedRgb = new(-0.08f, 0.02f, 0.06f), BlueRgb = new(0.12f, 0.00f, -0.04f),
        },
        new()
        {
            CameraId = "kodak_vision3_2383", Brand = "Kodak",
            Name = "Vision3 2383 Cinema Print",
            Description = "Classic 35mm Hollywood theatrical print film with rich teal shadows, golden highlights, and AgX roll-off.",
            Temp = 0.02f, Highlights = -0.10f, Shadows = 0.04f, Clarity = 0.22f, Vibrance = 0.08f,
            CurveContrast = 0.28f, CurveGamma = -0.01f, CurveBlackFade = 0.04f, CurveWhiteRoll = -0.08f,
            RedRgb = new(-0.10f, 0.04f, 0.12f), GreenRgb = new(0.02f, 0.00f, -0.03f), BlueRgb = new(0.14f, -0.04f, -0.14f),
            TonemapMode = 1, TonemapBlend = 0.35f,
        },
    ];
}
