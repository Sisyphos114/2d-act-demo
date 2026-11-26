// WaterReflection.shader —— 像素风 2D 水面（Built-in 管线）
//   效果：静止镜面反射 + 水面静态高光带 + 水下蓝绿渐变遮罩（波纹已移除）
//   用法：挂在水面 Quad 材质上，由 WaterReflection.cs 每帧写入 _ReflectionTex。
Shader "Custom/WaterReflection"
{
    Properties
    {
        // 反射贴图（由脚本每帧写入）
        _ReflectionTex ("Reflection RT", 2D) = "black" {}

        // 基础颜色
        _SurfaceColor  ("水面底色", Color) = (0.18, 0.55, 0.72, 1)
        _DeepColor     ("深水颜色", Color) = (0.04, 0.22, 0.30, 1)
        _Opacity       ("整体不透明度", Range(0, 1)) = 0.92

        // 反射强度
        _ReflectionStrength ("反射强度", Range(0, 1)) = 0.6

        // 水面高光带（像素风常见的一条亮线）
        _GlowColor     ("高光颜色", Color) = (0.75, 0.95, 1.0, 1)
        _GlowWidth     ("高光带宽度", Range(0, 0.15)) = 0.04
        _GlowIntensity ("高光强度", Range(0, 2)) = 1.2
        _GlowSoftness  ("高光柔和度", Range(0.001, 0.1)) = 0.02

        // 水下遮罩
        _DepthTint     ("深水染色强度", Range(0, 1)) = 0.6
        _BottomFade    ("底部渐隐", Range(0, 1)) = 0.5

        // 像素风开关
        [Toggle]_PixelStyle ("像素风格（硬边高光）", Float) = 1
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" "PreviewType"="Plane" }
        Cull Off ZWrite Off
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_local _ _PIXELSTYLE_ON
            #include "UnityCG.cginc"

            sampler2D _ReflectionTex;
            fixed4 _SurfaceColor, _DeepColor, _GlowColor;
            float _Opacity, _ReflectionStrength;
            float _GlowWidth, _GlowIntensity, _GlowSoftness;
            float _DepthTint, _BottomFade;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float4 scr : TEXCOORD0;
                float2 uv : TEXCOORD1;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.scr = ComputeScreenPos(o.pos);
                o.uv = v.uv;
                return o;
            }

            // 简单的伪随机
            float hash(float2 p)
            {
                return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453);
            }

            fixed4 frag(v2f i) : SV_Target
            {
                float depth = 1.0 - i.uv.y;   // 0=水面线，1=Quad底
                float2 suv = i.scr.xy / i.scr.w;

                // === 1) 反射采样（垂直镜像，静止无波动） ===
                float2 ruv = saturate(float2(suv.x, 1.0 - suv.y));
                fixed4 refl = tex2D(_ReflectionTex, ruv);

                // === 2) 基础水面色 + 深水渐变 ===
                // 无反射内容时显示水面底色
                fixed3 baseColor = lerp(_SurfaceColor.rgb, refl.rgb, saturate(refl.a) * _ReflectionStrength);
                // 越深越向深水色渐变
                baseColor = lerp(baseColor, _DeepColor.rgb, _DepthTint * saturate(depth * 1.2));

                // === 3) 水面高光带（水面线附近一条亮线） ===
                // 像素风：硬边；非像素风：柔和渐变
                float glowDist = abs(depth - _GlowWidth * 0.5);
                float glowMask;
                #ifdef _PIXELSTYLE_ON
                    glowMask = 1.0 - step(_GlowWidth, glowDist);
                #else
                    glowMask = 1.0 - smoothstep(0.0, _GlowSoftness + _GlowWidth, glowDist);
                #endif
                // 静态高光带（无波动）
                baseColor += _GlowColor.rgb * glowMask * _GlowIntensity;

                // === 4) 底部渐隐 ===
                float a = _Opacity * (1.0 - _BottomFade * smoothstep(0.4, 1.0, depth));

                return fixed4(baseColor, a);
            }
            ENDCG
        }
    }
}
