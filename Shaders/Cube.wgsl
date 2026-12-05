struct Frame {
    viewProjection: mat4x4<f32>,
    world: mat4x4<f32>,
}

struct VertexInput {
    @location(0) position: vec3f,
    @location(1) normal: vec3f,
    @location(2) color: vec3f,
}

struct VertexOutput {
    @builtin(position) position: vec4f,
    @location(0) color: vec3f,
}

@group(0) @binding(0) var<uniform> frame: Frame;

@vertex
fn vs(input: VertexInput) -> VertexOutput {
    let world3 = mat3x3f(frame.world[0].xyz, frame.world[1].xyz, frame.world[2].xyz);
    let normal = normalize(world3 * input.normal);
    let light = normalize(vec3f(0.35, 0.85, 0.4));
    let shade = 0.28 + 0.72 * max(dot(normal, light), 0.0);

    var output: VertexOutput;
    output.color = input.color * shade;
    // Brutal's perspective matrix is OpenGL clip space. WebGPU depth is 0..1.
    var clip = frame.viewProjection * frame.world * vec4f(input.position, 1.0);
    clip.z = clip.z * 0.5 + clip.w * 0.5;
    output.position = clip;
    return output;
}

@fragment
fn fs(input: VertexOutput) -> @location(0) vec4f {
    return vec4f(input.color, 1.0);
}
