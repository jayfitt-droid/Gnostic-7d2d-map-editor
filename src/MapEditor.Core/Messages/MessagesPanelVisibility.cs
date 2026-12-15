namespace MapEditor.Core.Messages;

/// <summary>When the Messages panel shows (#638): only when a world is open, so the start screen stays clear.</summary>
public static class MessagesPanelVisibility
{
    public static bool IsShown(bool hasWorld, bool showMessages) => hasWorld && showMessages;
}
