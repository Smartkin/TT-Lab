namespace TT_Lab.Attributes;

// The parameters data gives its editors ([EditorParam(EditorParams.X, value)]), the editors' own constants are these
public static class EditorParams
{
    // Lists
    public const string ItemIndexAsChars = "DOCUMENT_COLLECTION_ITEM_INDEX_AS_CHARS";
    public const string ItemCaptionPrefix = "DOCUMENT_COLLECTION_FIELD_ITEM_CAPTION_PREFIX";
    // The elements' field shown next to their index, their Name by default; a link shows its asset's name (an OGI's material slots)
    public const string ItemCaptionField = "DOCUMENT_COLLECTION_ITEM_CAPTION_FIELD";
    public const string IsCollectionEditable = "DOCUMENT_COLLECTION_IS_EDITABLE";
    // The most elements the game takes, like a material's 4 shaders
    public const string MaxCount = "DOCUMENT_COLLECTION_MAX_COUNT";
    // The editor of the elements (an EditorKeys key), when they need another editor than their type's (a spline's samples)
    public const string ElementEditor = "DOCUMENT_COLLECTION_ELEMENT_EDITOR";

    // Links
    public const string BrowseType = "URI_LINK_FIELD_BROWSE_TYPE_NAME";
    // A LinkScope
    public const string BrowseScope = "URI_LINK_FIELD_BROWSE_SCOPE";
    public const string OpenInInspector = "URI_LINK_FIELD_OPEN_IN_INSPECTOR";
    // Name of a boolean property on the browsed assets, assets where it's true can't be linked
    public const string BrowseExcludeWhen = "URI_LINK_FIELD_BROWSE_EXCLUDE_WHEN";
    public const string BrowseExcludeOwnerChunk = "URI_LINK_FIELD_BROWSE_EXCLUDE_OWNER_CHUNK";
    public const string IncludeEmpty = "URI_LINK_FIELD_BROWSE_INCLUDE_EMPTY";

    // Text fields
    public const string TextFieldConverter = "TEXT_FIELD_CONVERTER_TYPE_NAME";
    public const string TextFieldStringLength = "TEXT_FIELD_STRING_LENGTH";
    public const string TextFieldNumberRange = "TEXT_FIELD_NUMBER_RANGE";
    // Names: the game keeps them a byte per character (NameRules)
    public const string TextFieldAsciiOnly = "TEXT_FIELD_ASCII_ONLY";

    // An Int32: the rows go in the order of theirs (0 without one), then as their properties are declared
    public const string ExplicitOrder = "DOCUMENT_MODEL_EXPLICIT_ORDER";
    // The property's own properties are laid out with the ones next to it instead of in an editor of its own, like an asset's data
    public const string Inline = "DOCUMENT_MODEL_INLINE";

    // Code
    public const string ValidateAgentLabCode = "CODE_EDITOR_VALIDATE_AGENT_LAB_CODE";
    public const string AgentLabCommandsOnly = "CODE_EDITOR_AGENT_LAB_COMMANDS_ONLY";
}
