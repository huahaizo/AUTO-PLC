using System;
using System.Collections.Generic;

namespace AUTO_PLC
{
    internal sealed class ChatSession
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public string ProjectPath { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
        public List<ChatMessage> Messages { get; set; }

        public ChatSession()
        {
            Messages = new List<ChatMessage>();
        }

        public override string ToString()
        {
            return string.IsNullOrWhiteSpace(Title) ? Id : Title;
        }
    }
}
