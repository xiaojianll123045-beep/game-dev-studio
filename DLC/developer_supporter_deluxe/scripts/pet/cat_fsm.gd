extends RefCounted

const CELL_STEP := 0.5
const STEPS := [Vector2i.RIGHT, Vector2i.LEFT, Vector2i.DOWN, Vector2i.UP]
const MAX_DELTA := 0.05
const WALK_SPEED := 0.58
const TURN_RATE := 6.5
const STRETCH_TIME := 2.4
const MAX_PATROL_STEPS := 14
const RESTORE_DELAY := 0.35
const EPSILON := 0.0001

var _rig
var _rng := RandomNumberGenerator.new()
var _coat: String
var _anchor := ""
var _revision := -1
var _region_valid := false
var _floor_y := 0.0
var _bounds := Rect2()
var _obstacles: Array = []
var _cells: Dictionary = {}
var _edges: Dictionary = {}
var _grid_origin := Vector2.ZERO
var _route := PackedVector2Array()
var _waypoint := 0
var _last_goal := Vector2.INF
var _spawn_point := Vector2.INF
var _restore_time := 0.0
var _placed := false
var _state := "nap"
var _age := 0.0
var _phase := 0.0
var _speed := 0.0
var _idle_time := 2.2
var _nap_time := 8.0


func _init(rig, initial_coat: String) -> void:
	_rig = rig
	_coat = initial_coat
	_rng.randomize()


func advance(cat: Node3D, delta: float, anchor: String, region: Dictionary, coat: String) -> void:
	if _coat != coat:
		_rig.apply_coat(cat, coat)
		_coat = coat

	var dt := clampf(delta, 0.0, MAX_DELTA)
	var revision := int(region.get("revision", -1))
	var valid := bool(region.get("valid", false))
	if anchor != _anchor or revision != _revision or valid != _region_valid:
		_prepare_region(cat, anchor, revision, valid, region)

	if _spawn_point.is_finite():
		_restore_time -= dt
		if _restore_time > 0.0:
			return
		_set_floor_position(cat, _spawn_point)
		_placed = true
		_spawn_point = Vector2.INF
		_begin_patrol(cat)

	if not _placed:
		cat.hide()
		return

	_age += dt
	match _state:
		"walk":
			_follow_route(cat, dt)
		"idle":
			_phase = fposmod(_phase + dt * 2.0, TAU)
			if _age >= _idle_time:
				_enter("stretch")
		"stretch":
			_phase = minf(_age / STRETCH_TIME, 1.0) * TAU
			if _age >= STRETCH_TIME:
				_enter("nap")
		"nap":
			_phase = fposmod(_phase + dt * 1.8, TAU)
			if _age >= _nap_time:
				_begin_patrol(cat)
	if not _placed:
		return
	_rig.apply_pose(cat, _state, _phase, _speed)
	cat.show()


func _prepare_region(cat: Node3D, anchor: String, revision: int, valid: bool, region: Dictionary) -> void:
	var was_placed := _placed
	var changed_anchor := anchor != _anchor
	_anchor = anchor
	_revision = revision
	_region_valid = valid
	_placed = false
	_spawn_point = Vector2.INF
	_last_goal = Vector2.INF
	_route.clear()
	_cells.clear()
	_edges.clear()
	_enter("nap")
	if not valid:
		cat.hide()
		return

	_bounds = region.get("bounds", Rect2())
	_floor_y = float(region.get("floor_y", 0.0))
	_obstacles = region.get("obstacles", [])
	# Bridge supplies already-shrunk bounds and already-expanded obstacles.
	for point in region.get("cells", []):
		if not (point is Vector2) or not _segment_clear(point, point):
			continue
		if _cells.is_empty():
			_grid_origin = point
		var key := _key(point)
		var expected := _grid_origin + Vector2(key) * CELL_STEP
		if expected.distance_squared_to(point) <= EPSILON * EPSILON:
			_cells[key] = point

	if _cells.is_empty():
		cat.hide()
		return

	# Build a four-neighbour graph only at layout revision boundaries.
	for key in _cells:
		var neighbours: Array[Vector2i] = []
		for step in STEPS:
			var other: Vector2i = key + step
			if _cells.has(other) and _segment_clear(_cells[key], _cells[other]):
				neighbours.append(other)
		_edges[key] = neighbours

	var here := Vector2(cat.position.x, cat.position.z)
	var nearby := _find_entry(here)
	if was_placed and not changed_anchor and nearby.is_finite() and is_equal_approx(cat.position.y, _floor_y):
		_placed = true
		_begin_patrol(cat)
		return

	# Never draw an actor crossing newly blocked space: hide it, then respawn
	# on a vetted grid centre. On first spawn, prefer a centre near the anchor.
	cat.hide()
	var best_distance := INF
	for point in _cells.values():
		var distance: float = here.distance_squared_to(point)
		if distance < best_distance:
			best_distance = distance
			_spawn_point = point
	_restore_time = RESTORE_DELAY


func _key(point: Vector2) -> Vector2i:
	return Vector2i(((point - _grid_origin) / CELL_STEP).round())


func _segment_clear(a: Vector2, b: Vector2) -> bool:
	if not a.is_finite() or not b.is_finite():
		return false
	if not _bounds.has_point(a) or not _bounds.has_point(b):
		return false
	# Exact for orthogonal grid edges; conservative for the short connector
	# from an existing position to a grid centre after a layout change.
	var min_x := minf(a.x, b.x) - EPSILON
	var max_x := maxf(a.x, b.x) + EPSILON
	var min_z := minf(a.y, b.y) - EPSILON
	var max_z := maxf(a.y, b.y) + EPSILON
	for rect in _obstacles:
		if max_x >= rect.position.x and min_x <= rect.end.x and max_z >= rect.position.y and min_z <= rect.end.y:
			return false
	return true


func _find_entry(here: Vector2) -> Vector2:
	var best := Vector2.INF
	var best_distance := 0.36 * 0.36
	var grid := _key(here)
	for x in range(-1, 2):
		for z in range(-1, 2):
			var key := grid + Vector2i(x, z)
			if not _cells.has(key):
				continue
			var point: Vector2 = _cells[key]
			var distance := here.distance_squared_to(point)
			if distance <= best_distance and _segment_clear(here, point):
				best = point
				best_distance = distance
	return best


func _begin_patrol(cat: Node3D) -> void:
	_route.clear()
	_waypoint = 0
	var here := Vector2(cat.position.x, cat.position.z)
	var start := _find_entry(here)
	if not start.is_finite():
		_placed = false
		cat.hide()
		return

	var origin := _key(start)
	var queue: Array[Vector2i] = [origin]
	var depth: Dictionary = {}
	depth[origin] = 0
	var previous: Dictionary = {}
	var cursor := 0
	var longest := 0
	# Bounded breadth-first search stays in this connected walkable component.
	while cursor < queue.size():
		var current := queue[cursor]
		cursor += 1
		var steps: int = depth[current]
		longest = maxi(longest, steps)
		if steps >= MAX_PATROL_STEPS:
			continue
		for next in _edges[current]:
			if depth.has(next):
				continue
			depth[next] = steps + 1
			previous[next] = current
			queue.append(next)

	if longest == 0 and here.distance_squared_to(start) <= EPSILON * EPSILON:
		_enter("nap")
		return

	var choices: Array[Vector2i] = []
	for key in queue:
		if key != origin and depth[key] >= mini(longest, 7) and _cells[key] != _last_goal:
			choices.append(key)
	var goal := origin
	if not choices.is_empty():
		goal = choices[_rng.randi_range(0, choices.size() - 1)]
	elif longest > 0:
		goal = queue.back()
	_last_goal = _cells[goal]

	var reverse := PackedVector2Array()
	while goal != origin:
		reverse.append(_cells[goal])
		goal = previous[goal]
	if here.distance_squared_to(start) > EPSILON * EPSILON:
		_route.append(start)
	for index in range(reverse.size() - 1, -1, -1):
		_route.append(reverse[index])
	_enter("walk")


func _follow_route(cat: Node3D, dt: float) -> void:
	if _waypoint >= _route.size():
		_enter("idle")
		return
	var here := Vector2(cat.position.x, cat.position.z)
	var target := _route[_waypoint]
	var offset := target - here
	var distance := offset.length()
	if distance <= EPSILON:
		_set_floor_position(cat, target)
		_waypoint += 1
		return

	# Turn toward +Z-facing rig without rounding across an unchecked corner.
	var yaw := atan2(offset.x, offset.y)
	cat.rotation.y = rotate_toward(cat.rotation.y, yaw, TURN_RATE * dt)
	var facing := absf(angle_difference(cat.rotation.y, yaw))
	var desired := WALK_SPEED * (1.0 - smoothstep(0.12, 0.80, facing))
	if _waypoint == _route.size() - 1:
		desired *= lerpf(0.40, 1.0, smoothstep(0.0, 0.35, distance))
	_speed = move_toward(_speed, desired, 2.5 * dt)
	var step := minf(distance, minf(_speed, desired) * dt)
	_set_floor_position(cat, target if step >= distance else here + offset * (step / distance))
	var actual_speed := step / dt if dt > 0.0 else 0.0
	_phase = fposmod(_phase + step * (9.0 / WALK_SPEED), TAU)
	if step >= distance:
		_waypoint += 1
		if _waypoint == _route.size():
			_enter("idle")
			return
	# During a tight corner the animation should plant its feet, not slide.
	_speed = actual_speed if actual_speed < _speed else _speed


func _set_floor_position(cat: Node3D, point: Vector2) -> void:
	cat.position = Vector3(point.x, _floor_y, point.y)


func _enter(state: String) -> void:
	_state = state
	_speed = 0.0
	_age = 0.0
	_phase = 0.0
	if state == "idle":
		_idle_time = _rng.randf_range(1.8, 3.1)
	elif state == "nap":
		_nap_time = _rng.randf_range(7.0, 11.0)
