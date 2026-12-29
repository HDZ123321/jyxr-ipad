using Game.Core.Model.Skills;

namespace Game.Godot.UI;

public static class CharacterSkillDetailActionFactory
{
	public static DetailPanelAction? CreateForgetAction(SkillInstance skill)
	{
		ArgumentNullException.ThrowIfNull(skill);

		return skill switch
		{
			FormSkillInstance or LegendSkillInstance => CreateDisabledForgetAction(),
			InternalSkillInstance { IsEquipped: true } => CreateDisabledForgetAction(),
			ExternalSkillInstance externalSkill => CreateForgetAction(externalSkill, () =>
				Game.CharacterService.RemoveExternalSkill(externalSkill.Owner, externalSkill.Id)),
			InternalSkillInstance internalSkill => CreateForgetAction(internalSkill, () =>
				Game.CharacterService.RemoveInternalSkill(internalSkill.Owner, internalSkill.Id)),
			SpecialSkillInstance specialSkill => CreateForgetAction(specialSkill, () =>
				Game.CharacterService.RemoveSpecialSkill(specialSkill.Owner, specialSkill.Id)),
			_ => null,
		};
	}

	private static DetailPanelAction CreateDisabledForgetAction() =>
		new("遗忘", false, () => Task.CompletedTask);

	private static DetailPanelAction CreateForgetAction(SkillInstance skill, Action action)
	{
		ArgumentNullException.ThrowIfNull(skill);
		ArgumentNullException.ThrowIfNull(action);
		return new DetailPanelAction(
			"遗忘",
			true,
			async () =>
			{
				var confirmed = await UIRoot.Instance.ShowConfirmAsync(
					$"确认让【{skill.Owner.Name}】遗忘【{skill.Name}】吗？\n（遗忘后该武学无法直接恢复）",
					ConfirmDialogTone.Danger);
				if (!confirmed)
				{
					return;
				}

				action();
				Game.Audio.PlaySfx("音效.恢复2");
				UIRoot.Instance.CloseDetailPanel();
			},
			CloseAfterExecute: false);
	}
}
