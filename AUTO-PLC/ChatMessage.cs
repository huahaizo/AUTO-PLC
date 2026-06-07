using System;

namespace AUTO_PLC
{
    internal sealed class ChatMessage
    {
        public string Role { get; set; }
        public string Content { get; set; }
        public DateTime CreatedAt { get; set; }

        public ChatMessage()
        {
        }

        public ChatMessage(string role, string content)
        {
            Role = role;
            Content = content;
            CreatedAt = DateTime.Now;
        }
    }
}
