shader_type spatial;
render_mode diffuse_burley, specular_schlick_ggx;

uniform sampler2D palette : source_color, filter_nearest, repeat_disable;
varying flat vec2 swatch;

void vertex() {
    swatch = INSTANCE_CUSTOM.xy;
}

void fragment() {
    ALBEDO = texture(palette, swatch).rgb;
    ROUGHNESS = 0.17;
    ALPHA = 0.14;
}
