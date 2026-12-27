shader_type spatial;
render_mode diffuse_burley, specular_schlick_ggx;

uniform sampler2D palette : source_color, filter_nearest, repeat_disable;
uniform float surface_roughness = 0.89;
uniform float surface_metallic = 0.0;
uniform vec4 lamp_color : source_color = vec4(0.902, 0.725, 0.494, 1.0);
uniform float lamp_energy = 0.0;
varying flat vec3 swatch;

void vertex() {
    swatch = INSTANCE_CUSTOM.rgb;
}

void fragment() {
    ALBEDO = swatch.z > 0.5 ? texture(palette, swatch.xy).rgb : COLOR.rgb;
    METALLIC = surface_metallic;
    ROUGHNESS = surface_roughness;
    EMISSION = lamp_color.rgb * lamp_energy;
}
