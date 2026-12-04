"""Gera src/Turbo.App/Themes/Logo.xaml: turbina desenhada do zero em vetor (DrawingImage).

Uso: python tools/logo.py src/Turbo.App/Themes/Logo.xaml
"""
import math, sys

out = sys.argv[1]

# Caixa 120 x 160. Carcaça redonda embaixo, bocal subindo pela esquerda e virando para a direita no topo, como um "6".
CX, CY, R = 62.0, 104.0, 52.0
f = lambda v: f"{v:.2f}".rstrip("0").rstrip(".")

def blades():
    paths = []
    n = 11
    for i in range(n):
        a = 2 * math.pi * i / n
        r0, r1, sweep = 7.5, 24.0, math.radians(48)
        p0 = (CX + r0 * math.cos(a), CY + r0 * math.sin(a))
        p1 = (CX + r1 * math.cos(a + sweep), CY + r1 * math.sin(a + sweep))
        # ponto de controle puxado para trás: pá curva
        rc, ac = 17.0, a + sweep * 0.25
        c = (CX + rc * math.cos(ac), CY + rc * math.sin(ac))
        paths.append(f"M{f(p0[0])},{f(p0[1])} Q{f(c[0])},{f(c[1])} {f(p1[0])},{f(p1[1])}")
    return " ".join(paths)

# Bocal: linha central da base da carcaça até a boca, desenhada com traço grosso.
pipe = "M28,112 C20,74 28,44 54,24"
# direção na boca: de (30,44) para (56,24)
ang = math.degrees(math.atan2(24 - 44, 54 - 28))
flange_rot = ang + 90
mouth = (56.5, 22.0)

xaml = f'''<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
    <!-- Logo do Turbo: turbina desenhada para o projeto, em vetor (gerada por tools/logo.py). -->
    <LinearGradientBrush x:Key="LogoMetal" StartPoint="0.1,0" EndPoint="0.9,1">
        <GradientStop Color="#FAFBFC" Offset="0"/>
        <GradientStop Color="#C9CDD4" Offset="0.38"/>
        <GradientStop Color="#8A9099" Offset="0.72"/>
        <GradientStop Color="#585D66" Offset="1"/>
    </LinearGradientBrush>
    <LinearGradientBrush x:Key="LogoPipe" StartPoint="0,0.5" EndPoint="1,0.5">
        <GradientStop Color="#7C828B" Offset="0"/>
        <GradientStop Color="#F4F5F7" Offset="0.42"/>
        <GradientStop Color="#B9BEC6" Offset="0.7"/>
        <GradientStop Color="#6C717A" Offset="1"/>
    </LinearGradientBrush>
    <RadialGradientBrush x:Key="LogoBore" Center="0.5,0.5" GradientOrigin="0.42,0.38" RadiusX="0.55" RadiusY="0.55">
        <GradientStop Color="#2A2C31" Offset="0"/>
        <GradientStop Color="#0B0B0D" Offset="1"/>
    </RadialGradientBrush>

    <DrawingImage x:Key="TurbineLogo">
        <DrawingImage.Drawing>
            <DrawingGroup>
                <!-- área fixa: mantém a proporção 120 x 160 -->
                <GeometryDrawing Brush="Transparent" Geometry="M0,0 H120 V160 H0 Z"/>
                <!-- tampa traseira, deslocada: dá profundidade -->
                <GeometryDrawing Brush="#3A3E45">
                    <GeometryDrawing.Geometry><EllipseGeometry Center="{f(CX + 8)},{f(CY - 5)}" RadiusX="{f(R - 2)}" RadiusY="{f(R - 2)}"/></GeometryDrawing.Geometry>
                </GeometryDrawing>
                <!-- bocal: contorno escuro e corpo metálico -->
                <GeometryDrawing Geometry="{pipe}"><GeometryDrawing.Pen><Pen Brush="#15161A" Thickness="34" StartLineCap="Flat" EndLineCap="Flat"/></GeometryDrawing.Pen></GeometryDrawing>
                <GeometryDrawing Geometry="{pipe}"><GeometryDrawing.Pen><Pen Brush="{{StaticResource LogoPipe}}" Thickness="29" StartLineCap="Flat" EndLineCap="Flat"/></GeometryDrawing.Pen></GeometryDrawing>
                <!-- boca do bocal: flange e furo -->
                <DrawingGroup>
                    <DrawingGroup.Transform><RotateTransform Angle="{f(flange_rot)}" CenterX="{f(mouth[0])}" CenterY="{f(mouth[1])}"/></DrawingGroup.Transform>
                    <GeometryDrawing Brush="{{StaticResource LogoMetal}}">
                        <GeometryDrawing.Pen><Pen Brush="#15161A" Thickness="2.2"/></GeometryDrawing.Pen>
                        <GeometryDrawing.Geometry><EllipseGeometry Center="{f(mouth[0])},{f(mouth[1])}" RadiusX="19.5" RadiusY="9"/></GeometryDrawing.Geometry>
                    </GeometryDrawing>
                    <GeometryDrawing Brush="#141518">
                        <GeometryDrawing.Geometry><EllipseGeometry Center="{f(mouth[0])},{f(mouth[1] + 0.6)}" RadiusX="13.5" RadiusY="5.6"/></GeometryDrawing.Geometry>
                    </GeometryDrawing>
                </DrawingGroup>
                <!-- carcaça -->
                <GeometryDrawing Brush="{{StaticResource LogoMetal}}">
                    <GeometryDrawing.Pen><Pen Brush="#15161A" Thickness="2.6"/></GeometryDrawing.Pen>
                    <GeometryDrawing.Geometry><EllipseGeometry Center="{f(CX)},{f(CY)}" RadiusX="{f(R)}" RadiusY="{f(R)}"/></GeometryDrawing.Geometry>
                </GeometryDrawing>
                <!-- brilho na borda de cima -->
                <GeometryDrawing Geometry="M{f(CX - 40)},{f(CY - 26)} A{f(R - 5)},{f(R - 5)} 0 0 1 {f(CX + 26)},{f(CY - 41)}">
                    <GeometryDrawing.Pen><Pen Brush="#80FFFFFF" Thickness="3" StartLineCap="Round" EndLineCap="Round"/></GeometryDrawing.Pen>
                </GeometryDrawing>
                <!-- anel da entrada -->
                <GeometryDrawing>
                    <GeometryDrawing.Brush>
                        <LinearGradientBrush StartPoint="0.9,1" EndPoint="0.1,0">
                            <GradientStop Color="#EDEFF2" Offset="0"/>
                            <GradientStop Color="#9CA1AA" Offset="0.55"/>
                            <GradientStop Color="#5A5F68" Offset="1"/>
                        </LinearGradientBrush>
                    </GeometryDrawing.Brush>
                    <GeometryDrawing.Pen><Pen Brush="#15161A" Thickness="2.2"/></GeometryDrawing.Pen>
                    <GeometryDrawing.Geometry><EllipseGeometry Center="{f(CX)},{f(CY)}" RadiusX="36" RadiusY="36"/></GeometryDrawing.Geometry>
                </GeometryDrawing>
                <!-- furo -->
                <GeometryDrawing Brush="{{StaticResource LogoBore}}">
                    <GeometryDrawing.Geometry><EllipseGeometry Center="{f(CX)},{f(CY)}" RadiusX="28" RadiusY="28"/></GeometryDrawing.Geometry>
                </GeometryDrawing>
                <!-- rotor -->
                <GeometryDrawing Geometry="{blades()}">
                    <GeometryDrawing.Pen><Pen Brush="#C3C7CE" Thickness="2.6" StartLineCap="Round" EndLineCap="Round"/></GeometryDrawing.Pen>
                </GeometryDrawing>
                <!-- cubo com o laranja do Turbo -->
                <GeometryDrawing Brush="#FF5A1F">
                    <GeometryDrawing.Pen><Pen Brush="#15161A" Thickness="1.6"/></GeometryDrawing.Pen>
                    <GeometryDrawing.Geometry><EllipseGeometry Center="{f(CX)},{f(CY)}" RadiusX="7" RadiusY="7"/></GeometryDrawing.Geometry>
                </GeometryDrawing>
                <GeometryDrawing Brush="#FFB08A">
                    <GeometryDrawing.Geometry><EllipseGeometry Center="{f(CX - 2)},{f(CY - 2)}" RadiusX="2.2" RadiusY="2.2"/></GeometryDrawing.Geometry>
                </GeometryDrawing>
            </DrawingGroup>
        </DrawingImage.Drawing>
    </DrawingImage>
</ResourceDictionary>
'''
open(out, "w", encoding="utf-8", newline="").write(xaml)
print("ok", out)
