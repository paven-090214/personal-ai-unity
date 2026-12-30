using System.Net.Sockets;
using PersonalAI.Actions;
using UnityEngine;

namespace PersonalAI.Bridge
{
    // Lets the AI on this computer ask what is in the room and what Kei shall do. While it is off nobody can connect.
    [DisallowMultipleComponent]
    [RequireComponent(typeof(ActionExecutor))]
    public sealed class AgentLink : MonoBehaviour
    {
        // Seconds until it is tried again to open the port.
        private const float Again = 5f;
        [SerializeField, Range(0, 65535), Tooltip("Port on this computer. 0 takes a free one.")] private int port = 47321;
        private RequestReader reader;
        private LineServer server;
        private float waited;
        private bool background;

        // Zero while it is not open.
        public int Port => server?.Port ?? 0;
        public int Clients => server?.Clients ?? 0;
        // Why it is not open, or null.
        public string Problem { get; private set; }

        private void OnEnable()
        {
            // The room lives on while the window of the AI is in front.
            background = Application.runInBackground;
            Application.runInBackground = true;
            Open();
        }

        private void Open()
        {
            waited = 0f;
            // Kept when it is switched off and on, so that earlier actions can still be asked for.
            reader ??= new RequestReader(GetComponent<ActionExecutor>());
            try
            {
                server = new LineServer(port, reader.Answer);
                Problem = null;
            }
            catch (SocketException error)
            {
                if (Problem == null) Debug.LogWarning($"The AI cannot connect: port {port} is not free ({error.SocketErrorCode}). Another Unity may be using it.", this);
                Problem = error.SocketErrorCode.ToString();
            }
        }

        private void Update()
        {
            if (server != null) server.Pump();
            else if ((waited += Time.unscaledDeltaTime) > Again) Open();
        }

        private void OnDisable()
        {
            server?.Dispose();
            server = null;
            Application.runInBackground = background;
        }
    }
}
