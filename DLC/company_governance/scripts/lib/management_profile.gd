extends RefCounted


# Each factor is one appointment's contribution to a productive studio month.
# Skill levels top out at 5. Eight shipped games, four high scores or four mentorships
# earn full credit for their respective experience components.
func for_role(employee: Dictionary, purpose: String) -> Dictionary:
	if employee.is_empty():
		return {}
	var tech := clampf(maxi(int(employee.program), maxi(int(employee.network), int(employee.ai))) / 5.0, 0.0, 1.0)
	var creative := clampf(maxi(int(employee.art), int(employee.audio)) / 5.0, 0.0, 1.0)
	var shipped := clampf(float(employee.projects) / 8.0, 0.0, 1.0)
	var hits := clampf(float(employee.high_scores) / 4.0, 0.0, 1.0)
	var mentoring := clampf(float(employee.mentorships) / 4.0, 0.0, 1.0)
	var efficiency := clampf(float(employee.trait_efficiency) - 1.0, -0.25, 0.25)
	var trait_id := str(employee.trait)
	var development_talent := efficiency + (0.10 if trait_id in ["Genius", "Perfectionist", "TechClean", "Mentor"] else 0.0)
	var sales_talent := efficiency * 0.5 + (0.12 if trait_id in ["Social", "Lucky", "Ambitious"] else 0.0)
	var sales_skills := 0.06 * tech + 0.16 * creative + 0.12 * hits + 0.05 * shipped
	var quality_skills := 0.0
	var publishing_skills := 0.0
	var quality_talent := 0.0
	var publishing_talent := 0.0
	match purpose:
		"studio":
			quality_skills = 0.22 * tech + 0.12 * creative + 0.08 * shipped
			quality_talent = development_talent
			publishing_skills = sales_skills
			publishing_talent = sales_talent
		"technical":
			quality_skills = 0.10 * tech
			quality_talent = 0.25 * (efficiency + (0.10 if trait_id == "TechClean" else 0.0))
		"quality":
			quality_skills = 0.08 * maxf(tech, creative) + 0.04 * hits
			quality_talent = 0.25 * development_talent
		"personnel":
			quality_skills = 0.07 * shipped + 0.04 * mentoring
			quality_talent = 0.25 * (efficiency + (0.10 if trait_id == "Mentor" else 0.0))
		"publishing":
			publishing_skills = 0.4 * sales_skills
			publishing_talent = 0.4 * sales_talent
		_:
			return {}
	employee["quality_factor"] = 1.0 + quality_skills + quality_talent
	employee["publishing_factor"] = 1.0 + publishing_skills + publishing_talent
	employee["quality_talent_bonus"] = quality_talent
	employee["publishing_talent_bonus"] = publishing_talent
	return employee


func studio_month(model: RefCounted, studio: Dictionary, people: Dictionary) -> Dictionary:
	var manager: Dictionary = model.manager_profile(model.active_lead(studio, people), "studio")
	var quality := float(manager.get("quality_factor", 1.0))
	var publishing := float(manager.get("publishing_factor", 1.0))
	for job: String in model.DEPARTMENTS:
		var department: Dictionary = model.state.departments[job]
		if int(department.mode) == 0:
			continue
		var support: Dictionary = model.manager_profile(model.active_lead(department, people), job)
		quality *= float(support.get("quality_factor", 1.0))
		publishing *= float(support.get("publishing_factor", 1.0))
	return {"quality_factor": quality, "publishing_factor": publishing}


func record_month(project: Dictionary, staffing: float, profile: Dictionary) -> void:
	var months := int(project.staff_months)
	project.quality = float(project.quality) + clampf(staffing, 0.5, 1.5) * float(profile.quality_factor)
	# Old saves have only quality and staff_months. Each earlier month counts at 1x.
	project.publishing_sum = float(project.get("publishing_sum", months)) + float(profile.publishing_factor)
	project.staff_months = months + 1


func project_publishing_factor(project: Dictionary) -> float:
	var months := int(project.get("staff_months", 0))
	return float(project.get("publishing_sum", months)) / months if months > 0 else 1.0
