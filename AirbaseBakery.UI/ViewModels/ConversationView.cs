using AirbaseBakery.Core.Models;

namespace AirbaseBakery.UI.ViewModels;

/// <summary>One conversation as either side sees it.</summary>
public sealed record ConversationView(Conversation Conversation, bool ForBakery);

/// <summary>A list of conversations, each with only its newest message loaded.</summary>
public sealed record ConversationList(IReadOnlyList<Conversation> Conversations, bool ForBakery);
