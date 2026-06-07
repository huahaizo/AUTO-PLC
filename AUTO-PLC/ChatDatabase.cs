using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace AUTO_PLC
{
    internal sealed class ChatDatabase
    {
        private readonly JavaScriptSerializer serializer = new JavaScriptSerializer();

        public string RootDirectory { get; private set; }

        public ChatDatabase()
            : this(string.Empty)
        {
        }

        public ChatDatabase(string rootDirectory)
        {
            RootDirectory = string.IsNullOrWhiteSpace(rootDirectory)
                ? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ChatDatabases")
                : rootDirectory;
            Directory.CreateDirectory(RootDirectory);
        }

        public List<ChatSession> LoadAll()
        {
            var sessions = new List<ChatSession>();
            foreach (string path in Directory.GetFiles(RootDirectory, "*.chatdb"))
            {
                try
                {
                    ChatSession session = LoadFromPath(path);
                    if (session != null)
                    {
                        sessions.Add(session);
                    }
                }
                catch
                {
                }
            }

            return sessions.OrderByDescending(s => s.UpdatedAt).ToList();
        }

        public ChatSession CreateNew()
        {
            var session = new ChatSession
            {
                Id = Guid.NewGuid().ToString("N"),
                Title = "新对话",
                CreatedAt = DateTime.Now,
                UpdatedAt = DateTime.Now
            };
            Save(session);
            return session;
        }

        public void Save(ChatSession session)
        {
            if (session == null)
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(session.Id))
            {
                session.Id = Guid.NewGuid().ToString("N");
            }

            session.UpdatedAt = DateTime.Now;
            string json = serializer.Serialize(session);
            File.WriteAllText(GetPath(session.Id), json);
        }

        public void Delete(string id)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                return;
            }

            string path = GetPath(id);
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }

        private ChatSession LoadFromPath(string path)
        {
            string json = File.ReadAllText(path);
            return serializer.Deserialize<ChatSession>(json);
        }

        private string GetPath(string id)
        {
            return Path.Combine(RootDirectory, id + ".chatdb");
        }
    }
}
