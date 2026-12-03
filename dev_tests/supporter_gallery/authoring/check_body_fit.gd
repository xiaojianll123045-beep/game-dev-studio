# godot --headless --path dev_tests/supporter_gallery --script res://authoring/check_body_fit.gd
extends SceneTree

const TOLERANCE := .001
var failures: Array[String] = []

func _initialize() -> void: call_deferred("check_gallery")

func bounds(node: MeshInstance3D) -> AABB:
	return node.global_transform * node.get_aabb()

func check_gallery() -> void:
	var gallery = load("res://gallery.tscn").instantiate()
	root.add_child(gallery)
	await process_frame
	var count := 0
	for sitting in [false,true,false]:
		gallery.set_seated(sitting)
		for exhibit in gallery.exhibits:
			if not exhibit.person: continue
			for figure in [exhibit.model,exhibit.reference]:
				var hip: MeshInstance3D = figure.find_child("Hips",true,false)
				var chest: MeshInstance3D = figure.find_child("Chest",true,false)
				if not bounds(hip).intersects(bounds(chest)): failures.append(exhibit.entry.id+" waist gap")
				for side in ["L","R"]:
					for chain in [["UpperArm","Forearm","Hand"],["Thigh","Shin","Foot"]]:
						var previous := chest if chain[0]=="UpperArm" else hip
						for joint in chain:
							var member: MeshInstance3D = figure.find_child(joint+side,true,false)
							if not bounds(previous).intersects(bounds(member)):
								failures.append(exhibit.entry.id+" separated at "+joint+side)
							previous = member
					var foot: MeshInstance3D = figure.find_child("Foot"+side,true,false)
					if absf(bounds(foot).position.y-gallery.PLINTH_TOP)>TOLERANCE:
						failures.append(exhibit.entry.id+" shoe/stand contact")
				if sitting:
					var seat: MeshInstance3D = exhibit.chair.get_child(0)
					if absf(bounds(seat).end.y-bounds(hip).position.y)>TOLERANCE:
						failures.append(exhibit.entry.id+" chair/hip contact")
					for part in exhibit.chair.get_children():
						if part.is_in_group("gallery_chair_leg") and absf(bounds(part).position.y-gallery.PLINTH_TOP)>TOLERANCE:
							failures.append(exhibit.entry.id+" chair/stand contact")
				count+=1
	for message in failures: push_error(message)
	print("Checked body mesh contact in ", count, " pose instances. Failures: ", failures.size())
	quit(0 if failures.is_empty() else 1)
