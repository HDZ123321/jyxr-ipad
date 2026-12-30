using Game.Application;
using Game.Application.Mods;
using Godot;
using GodotFileAccess = global::Godot.FileAccess;

namespace Game.Godot.UI.ModLauncher;

public partial class ModLauncherPanel : Control
{
	private const string ClientAuthor = "虹乡俗人";
	private const string ClientVersionSetting = "application/config/version";
	private const string StoragePermission = "android.permission.MANAGE_EXTERNAL_STORAGE";
	private const string BundledModsArchiveResourcePath = "res://bundled_mods/bundled-mods.zip";
	private const string BundledModsManifestResourcePath = "res://bundled_mods/bundled-mods.manifest.txt";
	private readonly IDiagnosticLogger _logger = new GodotDiagnosticLogger(GD.Print, GD.PushWarning, GD.PushError);

	private ModShowcasePage _showcasePage = null!;
	private Button _startLoadoutButton = null!;
	private Button _importModButton = null!;
	private FileDialog _importModDialog = null!;
	private Label _clientVersionLabel = null!;
	private ColorRect _loadingOverlay = null!;
	private Label _loadingTitleLabel = null!;
	private float _baseImportButtonTop;
	private float _baseImportButtonBottom;
	private float _baseVersionLabelTop;
	private float _baseVersionLabelBottom;
	private ProjectDataRoot _projectDataRoot = null!;
	private string _modSetupMessage = string.Empty;
	private bool _waitingForStoragePermission;
	private bool _isBusy;

	public override void _Ready()
	{
		_showcasePage = GetNode<ModShowcasePage>("%ModShowcasePage");
		_startLoadoutButton = GetNode<Button>("%StartLoadoutButton");
		_importModButton = GetNode<Button>("%ImportModButton");
		_importModDialog = GetNode<FileDialog>("%ImportModDialog");
		_clientVersionLabel = GetNode<Label>("%ClientVersionLabel");
		_loadingOverlay = GetNode<ColorRect>("%LoadingOverlay");
		_loadingTitleLabel = GetNode<Label>("%LoadingTitleLabel");

		_baseImportButtonTop = _importModButton.OffsetTop;
		_baseImportButtonBottom = _importModButton.OffsetBottom;
		_baseVersionLabelTop = _clientVersionLabel.OffsetTop;
		_baseVersionLabelBottom = _clientVersionLabel.OffsetBottom;
		GetViewport().SizeChanged += ApplySafeArea;
		ApplySafeArea();

		var clientVersion = ProjectSettings.GetSetting(ClientVersionSetting).AsString();
		_clientVersionLabel.Text = $"XR 客户端 v{clientVersion} · 重制：{ClientAuthor} · 原作：汉家松鼠";
		_startLoadoutButton.Pressed += OnStartPressed;
		const bool showImportButton = true;
		_importModButton.Visible = showImportButton;
		ConfigureFooterLayout(showImportButton);
		_importModButton.Pressed += OnImportPressed;
		_importModDialog.FileSelected += OnImportFileSelected;
		_showcasePage.SelectionChanged += RefreshActions;
		_showcasePage.RefreshRequested += OnRefreshRequested;

		_projectDataRoot = ProjectDataRootResolver.Resolve();
		var permissionHint = OS.HasFeature("android") || OS.HasFeature("web_android")
			? "权限：需要开启“允许管理所有文件”，才能读取 MOD 和保存游戏数据。"
			: OS.HasFeature("ios") || OS.HasFeature("web_ios")
				? "文件共享：可在 iPadOS「文件」App →「我的 iPad」→「金庸群侠传XR」中直接管理 mods 与 userdata，或点击右下角「导入 ZIP」导入第三方 MOD。"
				: "权限：确认当前用户可以读取 MOD 目录和其中的文件，也可点击右下角「导入 ZIP」一键导入或更新 MOD。";
		_modSetupMessage =
			$"未找到可用的 MOD，请依次检查：\n\n" +
			$"版本：当前客户端 v{clientVersion}，请使用与该客户端匹配的 MOD 和资源包。\n\n" +
			$"{permissionHint}\n\n" +
			$"文件：请将完整 MOD 解压到下方目录，避免多套一层文件夹；每个 MOD 文件夹内应直接包含 mod.json，主 MOD 还需包含 data 文件夹和所需资源包。\n\n" +
			$"扫描目录：{_projectDataRoot.ModsDirectoryPath}\n\n" +
			"处理后点击“重新扫描”。";
		_ = InitializeBundledModsAndRefreshAsync();
	}

	public override void _ExitTree()
	{
		if (GetViewport() is { } viewport)
		{
			viewport.SizeChanged -= ApplySafeArea;
		}

		base._ExitTree();
	}

	private void ApplySafeArea()
	{
		var insets = SafeAreaInsets.GetViewportInsets(this);
		var bottomShift = insets.Bottom;
		_importModButton.OffsetTop = _baseImportButtonTop - bottomShift;
		_importModButton.OffsetBottom = _baseImportButtonBottom - bottomShift;
		_clientVersionLabel.OffsetTop = _baseVersionLabelTop - bottomShift;
		_clientVersionLabel.OffsetBottom = _baseVersionLabelBottom - bottomShift;
	}

	private void ConfigureFooterLayout(bool showImportButton)
	{
		_clientVersionLabel.OffsetLeft = 241f;
		if (showImportButton)
		{
			_clientVersionLabel.OffsetRight = _importModButton.OffsetLeft - 30f;
			_clientVersionLabel.HorizontalAlignment = HorizontalAlignment.Left;
		}
		else
		{
			_clientVersionLabel.OffsetRight = 1655f;
			_clientVersionLabel.HorizontalAlignment = HorizontalAlignment.Center;
		}
	}

	private async Task InitializeBundledModsAndRefreshAsync()
	{
		if (_isBusy)
		{
			return;
		}

		try
		{
			if (!HasStoragePermission())
			{
				OnRefreshRequested();
				return;
			}

			// 1. Prefer filesystem bundled_mods directory (iOS .app/bundled_mods or desktop sibling bundled_mods).
			var probe = ProjectDataRootResolver.ProbeBundledModsDirectory(_projectDataRoot);
			if (probe.ResolvedPath is not null)
			{
				if (!BundledModInstaller.HasPendingBundledMods(probe.ResolvedPath, _projectDataRoot))
				{
					RefreshMods();
					return;
				}

				_logger.Info($"Resolved bundled mods directory: {probe.ResolvedPath}");
				var isUpgrade = BundledModInstaller.HasAnyInstalledMod(_projectDataRoot);
				SetBusy(true, isUpgrade
					? "检测到新版内置 MOD，正在自动升级数据文件，请稍候…"
					: "首次启动：正在初始化内置基础 MOD，请稍候…");
				await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
				var result = await Task.Run(() => BundledModInstaller.EnsureInitialized(
					probe.ResolvedPath,
					_projectDataRoot,
					message => _logger.Info(message)));
				if (!GodotObject.IsInstanceValid(this) || !IsInsideTree())
				{
					return;
				}

				SetBusy(false);
				if (RefreshMods())
				{
					if (result.Status == BundledModInstallStatus.Installed)
					{
						var summary = FormatBundledInstallSummary(result);
						if (!string.IsNullOrEmpty(summary))
						{
							_showcasePage.ShowMessage(summary, isError: false);
						}
					}
					else if (result.Status == BundledModInstallStatus.NoBundledMods)
					{
						_showcasePage.ShowLoadError(
							$"内置 MOD 目录中未找到有效的 mod.json：{probe.ResolvedPath}");
					}
				}
				return;
			}

			// 2. Fallback to embedded bundled-mods.zip inside res:// (used by full Android APK builds).
			if (GodotFileAccess.FileExists(BundledModsArchiveResourcePath))
			{
				var needsArchiveInit = true;
				if (GodotFileAccess.FileExists(BundledModsManifestResourcePath))
				{
					using var manifestFile = GodotFileAccess.Open(BundledModsManifestResourcePath, GodotFileAccess.ModeFlags.Read);
					if (manifestFile is not null)
					{
						var manifestIds = manifestFile.GetAsText()
							.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
						needsArchiveInit = BundledModInstaller.NeedsArchiveInitialization(manifestIds, _projectDataRoot);
					}
				}
				else if (BundledModInstaller.HasAnyInstalledMod(_projectDataRoot))
				{
					needsArchiveInit = false;
				}

				if (!needsArchiveInit)
				{
					RefreshMods();
					return;
				}

				_logger.Info($"Resolved embedded bundled mods archive: {BundledModsArchiveResourcePath}");
				var isArchiveUpgrade = BundledModInstaller.HasAnyInstalledMod(_projectDataRoot);
				SetBusy(true, isArchiveUpgrade
					? "检测到新版内置 MOD（万千群侠传 3.96），正在自动升级，请稍候…"
					: "首次启动：正在解压内置 MOD（万千群侠传 3.96），请稍候…");
				await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
				var archiveResult = await Task.Run(InstallEmbeddedBundledArchive);
				if (!GodotObject.IsInstanceValid(this) || !IsInsideTree())
				{
					return;
				}

				SetBusy(false);
				if (RefreshMods() && archiveResult.Status == BundledModInstallStatus.Installed)
				{
					var summary = FormatBundledInstallSummary(archiveResult);
					if (!string.IsNullOrEmpty(summary))
					{
						_showcasePage.ShowMessage(summary, isError: false);
					}
				}
				return;
			}

			if (BundledModInstaller.HasAnyInstalledMod(_projectDataRoot))
			{
				RefreshMods();
				return;
			}

			var probedSummary = probe.ProbedPaths.Count > 0
				? string.Join(", ", probe.ProbedPaths)
				: "(none)";
			_logger.Warning($"Bundled mods directory not found. Probed: {probedSummary}. Error: {probe.DiagnosticError ?? "none"}");
			OnRefreshRequested();
			if (!string.IsNullOrWhiteSpace(probe.DiagnosticError))
			{
				_showcasePage.ShowLoadError($"探测内置 MOD 目录失败：{probe.DiagnosticError}");
			}
			else if (OS.HasFeature("ios"))
			{
				_showcasePage.ShowLoadError(
					$"未找到应用内置 MOD 目录（bundled_mods）。已探测：{string.Join("；", probe.ProbedPaths.Take(4))}");
			}
		}
		catch (Exception exception)
		{
			_logger.Error("Initializing bundled mods failed.", exception);
			if (GodotObject.IsInstanceValid(this) && IsInsideTree())
			{
				SetBusy(false);
				RefreshMods();
				_showcasePage.ShowLoadError($"内置 MOD 初始化失败：{exception.Message}");
			}
		}
	}

	private BundledModInstallResult InstallEmbeddedBundledArchive()
	{
		using var source = GodotFileAccess.Open(BundledModsArchiveResourcePath, GodotFileAccess.ModeFlags.Read)
			?? throw new IOException($"无法读取内置 MOD 压缩包：{GodotFileAccess.GetOpenError()}");
		Directory.CreateDirectory(_projectDataRoot.LauncherDirectoryPath);
		var tempArchivePath = Path.Combine(_projectDataRoot.LauncherDirectoryPath, $"bundled-{Guid.NewGuid():N}.zip");
		using var archive = new FileStream(
			tempArchivePath,
			FileMode.CreateNew,
			System.IO.FileAccess.ReadWrite,
			FileShare.None,
			bufferSize: 81920,
			FileOptions.DeleteOnClose);
		while (true)
		{
			var buffer = source.GetBuffer(1024 * 1024);
			if (buffer.Length == 0) break;
			archive.Write(buffer);
		}
		if (source.GetError() is not (Error.Ok or Error.FileEof))
		{
			throw new IOException("读取内置 MOD 压缩包失败。");
		}
		archive.Position = 0;
		return BundledModInstaller.EnsureInitializedFromArchive(
			archive,
			_projectDataRoot,
			message => _logger.Info(message));
	}

	public override void _Notification(int what)
	{
		if (what == NotificationApplicationFocusIn && IsNodeReady() && !_isBusy && _waitingForStoragePermission)
		{
			if (HasStoragePermission())
			{
				_waitingForStoragePermission = false;
				_ = InitializeBundledModsAndRefreshAsync();
			}
			else
			{
				RefreshMods();
			}
		}
	}

	private static bool HasStoragePermission() =>
		!OS.HasFeature("android") || OS.GetGrantedPermissions().Contains(StoragePermission);

	private void OnRefreshRequested()
	{
		if (_isBusy) return;
		if (HasStoragePermission())
		{
			RefreshMods();
			return;
		}

		ShowStoragePermissionRequired();
		_waitingForStoragePermission = true;
		if (OS.RequestPermission(StoragePermission))
		{
			_waitingForStoragePermission = false;
			_ = InitializeBundledModsAndRefreshAsync();
		}
	}

	private void ShowStoragePermissionRequired()
	{
		_showcasePage.SetEmptyStateMessage(
			"需要文件访问权限\n\n" +
			"请在系统授权页面开启“允许管理所有文件”，返回游戏后将自动扫描 MOD。\n\n" +
			"如果尚未授权，请点击“前往授权”。\n\n" +
			$"数据目录：{_projectDataRoot.Path}");
		_showcasePage.SetRefreshButtonText("前往授权");
		_showcasePage.Configure([], LauncherSettingsRecord.Empty);
	}

	private void OnStartPressed()
	{
		if (_showcasePage.ResolvedLoadout is { } loadout)
		{
			OnStartRequested(loadout);
		}
	}

	private void RefreshActions()
	{
		_startLoadoutButton.Disabled = _showcasePage.ResolvedLoadout is null || _isBusy;
		_importModButton.Disabled = _isBusy || !HasStoragePermission();
	}

	private void SetBusy(bool busy, string? title = null)
	{
		_isBusy = busy;
		if (title is not null) _loadingTitleLabel.Text = title;
		_loadingOverlay.Visible = busy;
		RefreshActions();
	}

	private void OnImportPressed()
	{
		if (_isBusy) return;
		if (!HasStoragePermission())
		{
			OnRefreshRequested();
			return;
		}
		_importModDialog.PopupCenteredRatio();
	}

	private async void OnImportFileSelected(string path)
	{
		if (_isBusy) return;
		SetBusy(true, "正在导入 MOD，请稍候…");
		try
		{
			await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
			var ids = await Task.Run(() => ImportArchive(path));
			if (!GodotObject.IsInstanceValid(this) || !IsInsideTree())
				return;
			if (RefreshMods())
				_showcasePage.ShowMessage($"导入完成：{string.Join("、", ids)}", isError: false);
		}
		catch (Exception exception)
		{
			_logger.Error("Importing MOD archive failed.", exception);
			if (GodotObject.IsInstanceValid(this) && IsInsideTree())
				_showcasePage.ShowLoadError($"导入失败：{exception.Message}");
		}
		finally
		{
			if (GodotObject.IsInstanceValid(this) && IsInsideTree())
				SetBusy(false);
		}
	}

	private IReadOnlyList<string> ImportArchive(string path)
	{
		// Android's system picker returns content:// URIs; System.IO cannot open them.
		using var source = GodotFileAccess.Open(path, GodotFileAccess.ModeFlags.Read)
			?? throw new IOException($"无法读取所选 ZIP：{GodotFileAccess.GetOpenError()}");
		Directory.CreateDirectory(_projectDataRoot.LauncherDirectoryPath);
		var archivePath = Path.Combine(_projectDataRoot.LauncherDirectoryPath, $"archive-{Guid.NewGuid():N}.zip");
		using var archive = new FileStream(archivePath, FileMode.CreateNew, System.IO.FileAccess.ReadWrite,
			FileShare.None, bufferSize: 81920, FileOptions.DeleteOnClose);
		while (true)
		{
			var buffer = source.GetBuffer(1024 * 1024);
			if (buffer.Length == 0) break;
			archive.Write(buffer);
		}
		if (source.GetError() is not (Error.Ok or Error.FileEof))
			throw new IOException("读取 ZIP 文件失败。");
		archive.Position = 0;
		return new ModArchiveImporter(_projectDataRoot).Import(archive);
	}

	private bool RefreshMods()
	{
		if (!HasStoragePermission())
		{
			ShowStoragePermissionRequired();
			return false;
		}

		_waitingForStoragePermission = false;
		_showcasePage.SetEmptyStateMessage(_modSetupMessage);
		_showcasePage.SetRefreshButtonText("重新扫描");
		try
		{
			var discovery = new ModRegistry(_projectDataRoot).DiscoverModsWithDiagnostics();
			foreach (var failure in discovery.Failures)
			{
				_logger.Error($"Failed to load mod at '{failure.ModDirectoryPath}': {failure.Reason}", failure.Exception);
			}

			var settings = new LauncherSettingsStore(_projectDataRoot.LauncherSettingsPath).LoadOrEmpty();
			_showcasePage.Configure(discovery.Mods, settings);
			if (discovery.Failures.Count > 0)
			{
				var first = discovery.Failures[0];
				var folderName = Path.GetFileName(first.ModDirectoryPath);
				var suffix = discovery.Failures.Count > 1
					? $"（另有 {discovery.Failures.Count - 1} 个 MOD 加载失败）"
					: string.Empty;
				_showcasePage.ShowLoadError($"MOD「{folderName}」加载失败：{first.Reason}{suffix}");
				return discovery.Mods.Count > 0;
			}

			return true;
		}
		catch (Exception exception)
		{
			_showcasePage.Configure([], LauncherSettingsRecord.Empty);
			GD.PushError(exception.ToString());
			_showcasePage.ShowLoadError(FormatLoadError(exception));
			return false;
		}
	}

	private static string FormatBundledInstallSummary(BundledModInstallResult result)
	{
		var parts = new List<string>(2);
		if (result.UpgradedModIds.Count > 0)
		{
			parts.Add($"已自动升级内置 MOD：{string.Join("、", result.UpgradedModIds)}");
		}

		if (result.InstalledModIds.Count > 0)
		{
			parts.Add($"已自动初始化内置 MOD：{string.Join("、", result.InstalledModIds)}");
		}

		return string.Join("；", parts);
	}

	private static string FormatLoadError(Exception exception) => exception switch
	{
		UnauthorizedAccessException => "文件访问被拒绝，请检查权限设置后重新扫描。",
		FileNotFoundException or DirectoryNotFoundException => "缺少所需文件，请完整解压 MOD 和配套资源包后重新扫描。",
		_ => $"加载失败，请检查客户端与 MOD 版本是否匹配、文件是否完整。\n详细原因：{exception.Message}",
	};

	private async void OnStartRequested(ModLoadout loadout)
	{
		if (_isBusy)
		{
			return;
		}

		SetBusy(true, $"正在加载《{loadout.PrimaryMod.Manifest.Name.Trim()}》与 {loadout.AddonMods.Count} 个扩展");

		try
		{
			await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
			GameRuntimeBootstrap.Initialize(loadout, GetTree());
			SaveLauncherSettings(loadout);
			var error = GetTree().ChangeSceneToFile(GameFlow.MainMenuScenePath);
			if (error != Error.Ok)
			{
				throw new InvalidOperationException($"Changing to main menu failed: {error}.");
			}
		}
		catch (Exception exception)
		{
			SetBusy(false);
			GD.PushError(exception.ToString());
			_showcasePage.ShowLoadError(FormatLoadError(exception));
		}
	}

	private void SaveLauncherSettings(ModLoadout loadout)
	{
		var store = new LauncherSettingsStore(_projectDataRoot.LauncherSettingsPath);
		store.Save(new LauncherSettingsRecord(
			LauncherSettingsRecord.CurrentVersion,
			loadout.PrimaryMod.ModId,
			loadout.AddonMods.Select(static mod => mod.ModId).ToArray()));
	}

}
