using System.Linq;
#nullable disable
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CUTarkovMedicalMod.Framework
{
    /// <summary>Together 5.x 按名称注册的消息通道，供医疗与武器模组共用。</summary>
    public static class TogetherMpTransport
    {
        private static Type Unwrap(Type t) => t.IsByRef ? (t.GetElementType() ?? t) : t;

        private static readonly Dictionary<string, Action<JToken>> ServerHandlers =
            new Dictionary<string, Action<JToken>>(StringComparer.Ordinal);
        private static readonly Dictionary<string, Action<JToken>> ClientHandlers =
            new Dictionary<string, Action<JToken>>(StringComparer.Ordinal);
        private static readonly HashSet<string> ServerReceivers = new HashSet<string>(StringComparer.Ordinal);
        private static readonly HashSet<string> ClientReceivers = new HashSet<string>(StringComparer.Ordinal);

        private static MethodInfo _registerServer;
        private static MethodInfo _createNamedWriter;
        private static MethodInfo _registerClient;
        private static MethodInfo _putString;
        private static MethodInfo _getString;
        private static MethodInfo _sendToServer;
        private static MethodInfo _serverSendToClients;
        private static PropertyInfo _allClientsExceptHost;
        private static Type _writerType;
        private static Type _readerType;
        private static Type _playerType;
        private static object _deliveryReliable;

        private sealed class ServerReceiver<TPlayer, TReader>
        {
            public string Channel;

            public void Receive(TPlayer player, TReader reader)
            {
                Dispatch(Channel, reader, true);
            }
        }

        private sealed class ClientReceiver<TReader>
        {
            public string Channel;

            public void Receive(TReader reader)
            {
                Dispatch(Channel, reader, false);
            }
        }

        public static bool RegisterServer(string channel, Action<JToken> handler)
        {
            if (string.IsNullOrEmpty(channel) || handler == null || !Resolve()) return false;
            ServerHandlers[channel] = handler;
            if (ServerReceivers.Contains(channel)) return true;

            try
            {
                var receiverType = typeof(ServerReceiver<,>).MakeGenericType(_playerType, _readerType);
                var receiver = Activator.CreateInstance(receiverType, true);
                receiverType.GetField("Channel").SetValue(receiver, channel);
                var receiveMethod = receiverType.GetMethod("Receive");
                var delegateType = _registerServer.GetParameters()[1].ParameterType;
                var callback = Delegate.CreateDelegate(delegateType, receiver, receiveMethod);
                _registerServer.Invoke(null, new object[] { channel, callback });
                ServerReceivers.Add(channel);
                return true;
            }
            catch (Exception ex)
            {
                ServerHandlers.Remove(channel);
                Plugin.Log.LogWarning($"[TogetherMpTransport] Register server '{channel}' failed: {ex.Message}");
                return false;
            }
        }

        public static bool RegisterClient(string channel, Action<JToken> handler)
        {
            if (string.IsNullOrEmpty(channel) || handler == null || !Resolve()) return false;
            ClientHandlers[channel] = handler;
            if (ClientReceivers.Contains(channel)) return true;

            try
            {
                var receiverType = typeof(ClientReceiver<>).MakeGenericType(_readerType);
                var receiver = Activator.CreateInstance(receiverType, true);
                receiverType.GetField("Channel").SetValue(receiver, channel);
                var receiveMethod = receiverType.GetMethod("Receive");
                var delegateType = _registerClient.GetParameters()[1].ParameterType;
                var callback = Delegate.CreateDelegate(delegateType, receiver, receiveMethod);
                _registerClient.Invoke(null, new object[] { channel, callback });
                ClientReceivers.Add(channel);
                return true;
            }
            catch (Exception ex)
            {
                ClientHandlers.Remove(channel);
                Plugin.Log.LogWarning($"[TogetherMpTransport] Register client '{channel}' failed: {ex.Message}");
                return false;
            }
        }

        public static bool SendToServer(string channel, JToken message)
        {
            if (message == null || !Resolve()) return false;
            try
            {
                var writer = CreateWriter(channel, message);
                if (writer == null) return false;
                _sendToServer.Invoke(null, new[] { _deliveryReliable, writer });
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[TogetherMpTransport] Send '{channel}' to server failed: {ex.Message}");
                return false;
            }
        }

        public static bool Broadcast(string channel, JToken message)
        {
            if (message == null || !KrokMpHelper.IsServer || !Resolve()) return false;
            try
            {
                var clients = _allClientsExceptHost.GetValue(null, null) as System.Collections.IEnumerable;
                if (clients == null) return false;
                var writer = CreateWriter(channel, message);
                if (writer == null) return false;
                _serverSendToClients.Invoke(null, new[] { _deliveryReliable, writer, clients });
                return true;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[TogetherMpTransport] Broadcast '{channel}' failed: {ex.Message}");
                return false;
            }
        }

        private static bool Resolve()
        {
            if (_registerServer != null && _registerClient != null && _putString != null &&
                _getString != null && _sendToServer != null && _serverSendToClients != null &&
                _allClientsExceptHost != null && _writerType != null && _readerType != null &&
                _playerType != null && _deliveryReliable != null) return true;

            var multiplayerType = AccessTools.TypeByName("Together.Multiplayer");
            var netType = AccessTools.TypeByName("Together.Net");
            var extensionsType = AccessTools.TypeByName("Together.MyLiteNetLibExtensions");
            _writerType = _createNamedWriter != null ? _createNamedWriter.ReturnType : ResolveType("LiteNetLib.Utils.NetDataWriter");
            _readerType = ResolveType("LiteNetLib.Utils.NetDataReader");
            _playerType = AccessTools.TypeByName("Together.ScavPlayer");
            var deliveryType = ResolveType("LiteNetLib.DeliveryMethod");
            if (multiplayerType == null || netType == null || extensionsType == null ||
                _writerType == null || _readerType == null || _playerType == null || deliveryType == null)
                return false;

            _registerServer = multiplayerType.GetMethods(BindingFlags.Public | BindingFlags.Static)
                .FirstOrDefault(m => m.Name == "RegisterCustomServerReceiver" && m.GetParameters().Length == 2);
            _registerClient = multiplayerType.GetMethods(BindingFlags.Public | BindingFlags.Static)
                .FirstOrDefault(m => m.Name == "RegisterCustomClientReceiver" && m.GetParameters().Length == 2);
            _createNamedWriter = AccessTools.Method(multiplayerType, "CreateNamedWriter", new[] { typeof(string) });
            _putString = AccessTools.Method(extensionsType, "Put",
                new[] { _writerType, typeof(string), typeof(bool) });
            _getString = AccessTools.Method(extensionsType, "Get",
                new[] { _readerType, typeof(string).MakeByRefType(), typeof(bool) });
            _sendToServer = AccessTools.Method(netType, "Client_Send", new[] { deliveryType.MakeByRefType(), _writerType.MakeByRefType() });
            _allClientsExceptHost = AccessTools.Property(AccessTools.TypeByName("Together.ServerMain"), "AllClientIdsExceptHost");
            _deliveryReliable = Enum.Parse(deliveryType, "ReliableOrdered");

            foreach (var method in netType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
            {
                if (method.Name != "Server_SendToClients") continue;
                var parameters = method.GetParameters();
                if (parameters.Length != 3 || Unwrap(parameters[0].ParameterType) != deliveryType ||
                    Unwrap(parameters[1].ParameterType) != _writerType) continue;
                var third = parameters[2].ParameterType;
                if (third == typeof(Array) || third == typeof(System.Collections.IEnumerable))
                {
                    _serverSendToClients = method;
                    break;
                }
            }

            return _registerServer != null && _registerClient != null && _createNamedWriter != null && _putString != null &&
                   _getString != null && _sendToServer != null && _serverSendToClients != null &&
                   _allClientsExceptHost != null;
        }

        private static Type ResolveType(string fullName)
        {
            return Type.GetType(fullName) ?? AccessTools.TypeByName(fullName);
        }

        private static object CreateWriter(string channel, JToken message)
        {
            try
            {
                var writer = _createNamedWriter.Invoke(null, new object[] { channel });
                var json = message.ToString(Formatting.None);
                _putString.Invoke(null, new object[] { writer, json, false });
                return writer;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[TogetherMpTransport] Create writer '{channel}' failed: {ex.Message}");
                return null;
            }
        }

        private static void Dispatch(string channel, object reader, bool server)
        {
            try
            {
                var args = new object[] { reader, null, true };
                _getString.Invoke(null, args);
                var json = args[1] as string;
                if (string.IsNullOrEmpty(json)) return;
                var token = JToken.Parse(json);
                Action<JToken> handler;
                var handlers = server ? ServerHandlers : ClientHandlers;
                if (handlers.TryGetValue(channel, out handler)) handler(token);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[TogetherMpTransport] Receive '{channel}' failed: {ex.Message}");
            }
        }
    }
}
