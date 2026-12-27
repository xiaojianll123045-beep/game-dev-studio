shader_type canvas_item;
render_mode unshaded;
uniform sampler2D desktop : hint_screen_texture, repeat_disable, filter_nearest;
void fragment() {
    vec3 colour = texture(desktop, SCREEN_UV).rgb;
    colour *= 1.0 - 0.12 * step(1.0, mod(FRAGCOORD.y, 3.0));
    COLOR = vec4(colour, 1.0);
}
