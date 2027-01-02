using System;

namespace IndustrialPark.MainWindow.Other;

internal interface IKeyboardActionTarget
{
    bool IsRendererCameraReady { get; }

    void CopySelectedAssets(bool includeReferences);
    void PasteAssets();
    void DeleteSelectedAssets();
    void ResetCamera();
    void ResetCameraRoll();
    void ToggleMouseMode();
    void AddArchiveEditor();
    void OpenLevel();
    void SelectPreviousTemplate();
    void SelectNextTemplate();
    void OpenInternalEditors();
    void OpenHeaderEditor();
    void OpenSelectedAssetArchiveEditor();
    void CloseMostForms();
    void HideSelectedAssets();
    void UnhideAllAssets();
    void DropSelectedAssets();
    void CycleGizmoMode();
    void RunGame();
    void ToggleCulling();
    void ToggleFog();
    void ToggleWireframe();
    void ToggleHideInvisibleMeshes();
    void ToggleLightKit();
    void ToggleMovementPreview();
    void ToggleVertexColors();
    void ToggleUIMode();
    void ToggleTextures();
    void IncreaseCameraSpeed();
    void DecreaseCameraSpeed();
    void IncreaseRotationSpeed();
    void DecreaseRotationSpeed();
    void ViewControls();
    void ViewConfig();
    void ViewAbout();
    void SaveAllOpenHIPs();
    void BuildAndRunPS2ISO();
    void CreateGameCubeBanner();
    void OpenNewScriptEditor();
    void OpenScriptEditor();
}

internal static class KeyboardActionDispatcher
{
    public static bool Dispatch(KeyboardAction action, IKeyboardActionTarget target, bool isShiftPressed)
    {
        ArgumentNullException.ThrowIfNull(target);

        switch (action)
        {
            case KeyboardAction.Copy:
                target.CopySelectedAssets(isShiftPressed);
                return true;
            case KeyboardAction.Paste:
                target.PasteAssets();
                return true;
            case KeyboardAction.Delete:
                target.DeleteSelectedAssets();
                return true;
            case KeyboardAction.ResetCamera:
                if (!target.IsRendererCameraReady)
                    return false;
                target.ResetCamera();
                return true;
            case KeyboardAction.ResetRoll:
                if (!target.IsRendererCameraReady)
                    return false;
                target.ResetCameraRoll();
                return true;
            case KeyboardAction.ToggleMouseMode:
                target.ToggleMouseMode();
                return true;
            case KeyboardAction.NewArchiveEditor:
                target.AddArchiveEditor();
                return true;
            case KeyboardAction.OpenLevel:
                target.OpenLevel();
                return true;
            case KeyboardAction.SelectPreviousTemplate:
                target.SelectPreviousTemplate();
                return true;
            case KeyboardAction.SelectNextTemplate:
                target.SelectNextTemplate();
                return true;
            case KeyboardAction.OpenInternalEditors:
                target.OpenInternalEditors();
                return true;
            case KeyboardAction.OpenHeaderEditor:
                target.OpenHeaderEditor();
                return true;
            case KeyboardAction.OpenSelectedAssetArchiveEditor:
                target.OpenSelectedAssetArchiveEditor();
                return true;
            case KeyboardAction.CloseMostForms:
                target.CloseMostForms();
                return true;
            case KeyboardAction.HideSelectedAssets:
                target.HideSelectedAssets();
                return true;
            case KeyboardAction.UnhideAllAssets:
                target.UnhideAllAssets();
                return true;
            case KeyboardAction.DropSelectedAssets:
                target.DropSelectedAssets();
                return true;
            case KeyboardAction.CycleGizmoMode:
                target.CycleGizmoMode();
                return true;
            case KeyboardAction.RunGame:
                target.RunGame();
                return true;
            case KeyboardAction.ToggleCulling:
                target.ToggleCulling();
                return true;
            case KeyboardAction.ToggleFog:
                target.ToggleFog();
                return true;
            case KeyboardAction.ToggleWireframe:
                target.ToggleWireframe();
                return true;
            case KeyboardAction.ToggleHideInvisibleMeshes:
                target.ToggleHideInvisibleMeshes();
                return true;
            case KeyboardAction.ToggleLightKit:
                target.ToggleLightKit();
                return true;
            case KeyboardAction.ToggleMovementPreview:
                target.ToggleMovementPreview();
                return true;
            case KeyboardAction.ToggleVertexColors:
                target.ToggleVertexColors();
                return true;
            case KeyboardAction.ToggleUIMode:
                target.ToggleUIMode();
                return true;
            case KeyboardAction.ToggleTextures:
                target.ToggleTextures();
                return true;
            case KeyboardAction.IncreaseCameraSpeed:
                if (!target.IsRendererCameraReady)
                    return false;
                target.IncreaseCameraSpeed();
                return true;
            case KeyboardAction.DecreaseCameraSpeed:
                if (!target.IsRendererCameraReady)
                    return false;
                target.DecreaseCameraSpeed();
                return true;
            case KeyboardAction.IncreaseRotationSpeed:
                if (!target.IsRendererCameraReady)
                    return false;
                target.IncreaseRotationSpeed();
                return true;
            case KeyboardAction.DecreaseRotationSpeed:
                if (!target.IsRendererCameraReady)
                    return false;
                target.DecreaseRotationSpeed();
                return true;
            case KeyboardAction.ViewControls:
                target.ViewControls();
                return true;
            case KeyboardAction.ViewConfig:
                target.ViewConfig();
                return true;
            case KeyboardAction.ViewAbout:
                target.ViewAbout();
                return true;
            case KeyboardAction.SaveAllOpenHIPs:
                target.SaveAllOpenHIPs();
                return true;
            case KeyboardAction.BuildAndRunPS2ISO:
                target.BuildAndRunPS2ISO();
                return true;
            case KeyboardAction.CreateGameCubeBanner:
                target.CreateGameCubeBanner();
                return true;
            case KeyboardAction.OpenNewScriptEditor:
                target.OpenNewScriptEditor();
                return true;
            case KeyboardAction.OpenScriptEditor:
                target.OpenScriptEditor();
                return true;
            default:
                return false;
        }
    }
}
