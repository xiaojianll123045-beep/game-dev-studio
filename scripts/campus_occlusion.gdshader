shader_type spatial;
render_mode unshaded, fog_disabled, cull_disabled, depth_draw_never, depth_test_disabled;
// The campus uses an orthographic camera. Relative linear depth is uniform across the screen.
uniform sampler2D depth_map : hint_depth_texture, repeat_disable, filter_nearest;
uniform sampler2D scene_color : hint_screen_texture, repeat_disable, filter_nearest;
void vertex() {
    POSITION = vec4(VERTEX.xy, 1.0, 1.0);
}
void fragment() {
    float center = texture(depth_map, SCREEN_UV).r;
    float contact = 0.0;
    for (int i = 0; i < 8; i++) {
        float angle = float(i) * 0.7853982;
        vec2 offset = vec2(cos(angle), sin(angle)) * 4.0 / VIEWPORT_SIZE;
        float delta = texture(depth_map, SCREEN_UV + offset).r - center;
        contact += smoothstep(0.00008, 0.0012, delta) * (1.0 - smoothstep(0.004, 0.012, delta));
    }
    ALBEDO = texture(scene_color, SCREEN_UV).rgb * (1.0 - 0.035 * contact);
    ALPHA = 1.0;
}
