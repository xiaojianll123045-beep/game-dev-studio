extends RefCounted

# The reviewed models are authored at twice office scale. SeatContact is the
# support point on the pelvis and the EmployeeCharacter origin is the chair top.
static func seat_at_desk(figure: Node3D) -> bool:
	var seat := figure.find_child("SeatContact", true, false) as Node3D
	if seat == null:
		return false
	for side in ["L", "R"]:
		var thigh := figure.find_child("Thigh" + side, true, false) as Node3D
		var shin := figure.find_child("Shin" + side, true, false) as Node3D
		var upper := figure.find_child("UpperArm" + side, true, false) as Node3D
		var forearm := figure.find_child("Forearm" + side, true, false) as Node3D
		if not thigh or not shin or not upper or not forearm:
			return false
		thigh.rotation.x = -PI / 2
		shin.rotation.x = PI / 2
		upper.rotation = Vector3(deg_to_rad(-81.0), 0, 0)
		forearm.rotation = Vector3(deg_to_rad(-26.0), 0, 0)
	figure.ready.connect(_bind_typing_arms.bind(figure), CONNECT_ONE_SHOT)
	var contact := seat.transform
	var ancestor := seat.get_parent() as Node3D
	while ancestor != figure:
		contact = ancestor.transform * contact
		ancestor = ancestor.get_parent() as Node3D
	figure.scale = Vector3.ONE * 0.5
	figure.position = -contact.origin * 0.5
	return true

static func _bind_typing_arms(figure: Node3D) -> void:
	for side in ["L", "R"]:
		var upper := figure.find_child("UpperArm" + side, true, false) as Node3D
		var forearm := upper.find_child("Forearm" + side, true, false) as Node3D
		_bind_keyboard_stroke(upper, forearm)

# Older hosts animate the elbow around -69 degrees on each frame. Keep that
# animation relative to the fitted rest pose. Hosts that fit both arms to the
# actual keyboard have already replaced these angles before the model is ready.
static func _bind_keyboard_stroke(upper: Node3D, forearm: Node3D) -> void:
	if not is_equal_approx(upper.rotation.x, deg_to_rad(-81.0)) or not is_equal_approx(forearm.rotation.x, deg_to_rad(-26.0)):
		return
	var stroke_center := deg_to_rad(-69.0)
	var joint := Node3D.new()
	joint.name = "TypingRest" + String(forearm.name)
	joint.position = forearm.position
	joint.rotation.x = forearm.rotation.x - stroke_center
	upper.add_child(joint)
	forearm.reparent(joint, false)
	forearm.position = Vector3.ZERO
	forearm.rotation.x = stroke_center
