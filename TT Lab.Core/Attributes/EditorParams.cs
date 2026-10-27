namespace TT_Lab.Attributes;

/// <summary>
/// The parameters data gives its editors (<see cref="EditorParamAttribute"/>: <c>[EditorParam(EditorParams.X, value)]</c>), the editors' own
/// constants are these. Each says the type of value it takes
/// </summary>
public static class EditorParams
{
    /// <summary>
    /// A <see cref="bool"/>: a list's elements are captioned by the character of each index's code past the space instead of the index
    /// (a font's characters)
    /// </summary>
    public const string ItemIndexAsChars = "DOCUMENT_COLLECTION_ITEM_INDEX_AS_CHARS";

    /// <summary>
    /// A <see cref="string"/>: what a list's elements are captioned with before their index (<c>Slot 3</c>); give it with
    /// <see cref="EditorParamWrappers.EditorCollectionItemPrefixAttribute"/>
    /// </summary>
    public const string ItemCaptionPrefix = "DOCUMENT_COLLECTION_FIELD_ITEM_CAPTION_PREFIX";

    /// <summary>
    /// A <see cref="string"/>, a property's name: the elements' field shown next to their index, their <c>Name</c> by default; a link shows
    /// its asset's alias (an OGI's material slots)
    /// </summary>
    public const string ItemCaptionField = "DOCUMENT_COLLECTION_ITEM_CAPTION_FIELD";

    /// <summary>
    /// A <see cref="bool"/>, true by default: whether the inspector adds and takes out a list's elements
    /// </summary>
    public const string IsCollectionEditable = "DOCUMENT_COLLECTION_IS_EDITABLE";

    /// <summary>
    /// An <see cref="int"/>: the most elements the game takes in a list, like a material's 4 shaders; the add button stops there and a
    /// build refuses longer lists
    /// </summary>
    public const string MaxCount = "DOCUMENT_COLLECTION_MAX_COUNT";

    /// <summary>
    /// A <see cref="string"/> key (an <see cref="EditorKeys"/> key or a plugin's) or an editor desc's <see cref="System.Type"/>: the editor of
    /// a list's elements, when they need another editor than their type's (a spline's samples)
    /// </summary>
    public const string ElementEditor = "DOCUMENT_COLLECTION_ELEMENT_EDITOR";

    /// <summary>
    /// A <see cref="System.Type"/>, an asset type: what a link field browses and takes; a link without one browses every asset
    /// </summary>
    public const string BrowseType = "URI_LINK_FIELD_BROWSE_TYPE_NAME";

    /// <summary>
    /// A <see cref="LinkScope"/>: which assets a link field's browser offers, the project's by default
    /// </summary>
    public const string BrowseScope = "URI_LINK_FIELD_BROWSE_SCOPE";

    /// <summary>
    /// A <see cref="bool"/>: following the link shows its asset in the inspector, a step back away, instead of opening its own tab
    /// </summary>
    public const string OpenInInspector = "URI_LINK_FIELD_OPEN_IN_INSPECTOR";

    /// <summary>
    /// A <see cref="string"/>, the name of a <see cref="bool"/> property of the browsed assets: the assets where it's true can't be linked
    /// </summary>
    public const string BrowseExcludeWhen = "URI_LINK_FIELD_BROWSE_EXCLUDE_WHEN";

    /// <summary>
    /// A <see cref="bool"/>: the chunk the link is in can't be linked (a chunk's links leave it out)
    /// </summary>
    public const string BrowseExcludeOwnerChunk = "URI_LINK_FIELD_BROWSE_EXCLUDE_OWNER_CHUNK";

    /// <summary>
    /// A <see cref="bool"/>: the browser offers the empty link (<see cref="Assets.LabURI.Empty"/>), where the game takes none; without it a
    /// link needs an asset
    /// </summary>
    public const string IncludeEmpty = "URI_LINK_FIELD_BROWSE_INCLUDE_EMPTY";

    /// <summary>
    /// A <see cref="System.Type"/>: the converter between a text field's text and its value, one of TT Lab's own (its converters aren't
    /// public); a number's own by default
    /// </summary>
    public const string TextFieldConverter = "TEXT_FIELD_CONVERTER_TYPE_NAME";

    /// <summary>
    /// A <see cref="uint"/>: the most characters a text field takes; longer text shows the field's error and isn't committed
    /// </summary>
    public const string TextFieldStringLength = "TEXT_FIELD_STRING_LENGTH";

    /// <summary>
    /// Two numbers, the lowest and the highest a text field takes (<c>new[] { 0, 127 }</c>); others show the field's error and aren't
    /// committed
    /// </summary>
    public const string TextFieldNumberRange = "TEXT_FIELD_NUMBER_RANGE";

    /// <summary>
    /// A <see cref="bool"/>: a text field takes plain ASCII alone, what names need (the game keeps them a byte per character)
    /// </summary>
    public const string TextFieldAsciiOnly = "TEXT_FIELD_ASCII_ONLY";

    /// <summary>
    /// An <see cref="int"/>: the rows go in the order of theirs (0 without one), then as their properties are declared
    /// </summary>
    public const string ExplicitOrder = "DOCUMENT_MODEL_EXPLICIT_ORDER";

    /// <summary>
    /// A <see cref="bool"/>: the property's own properties are laid out with the ones next to it instead of in an editor of its own, like
    /// an asset's data
    /// </summary>
    public const string Inline = "DOCUMENT_MODEL_INLINE";

    /// <summary>
    /// A <see cref="bool"/>: the code editor checks the text as an AgentLab script while it's typed, with completion and hints
    /// </summary>
    public const string ValidateAgentLabCode = "CODE_EDITOR_VALIDATE_AGENT_LAB_CODE";

    /// <summary>
    /// A <see cref="bool"/>: the AgentLab text is a list of commands alone (an object's command pack)
    /// </summary>
    public const string AgentLabCommandsOnly = "CODE_EDITOR_AGENT_LAB_COMMANDS_ONLY";
}
