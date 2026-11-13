Imports System.IO
Imports System.Security.Cryptography
Imports System.Text
Imports Newtonsoft.Json

Module SecureXIQSEStorage
    Private ReadOnly dpapiHeader As Byte() = Encoding.ASCII.GetBytes("DPAPI1")
    Private ReadOnly dpapiEntropy As Byte() = Encoding.UTF8.GetBytes("ACLI Session Manager XIQ-SE storage v1")
    Private ReadOnly key_old As Byte() = Encoding.UTF8.GetBytes("0123456789ABCDEF0123456789ABCDEF") ' 32 Bytes Key
    Private ReadOnly iv_old As Byte() = Encoding.UTF8.GetBytes("ABCDEF0123456789") ' 16 Bytes IV
    Private ReadOnly key As Byte() = Encoding.UTF8.GetBytes("DmbJ\L~R#RMXiL54d0gY+oIrs7NtDfX8") ' 32 Bytes Key
    Private ReadOnly iv As Byte() = Encoding.UTF8.GetBytes("vn@nUR50Z~uBQ-;3") ' 16 Bytes IV

    ' Datenstruktur für die Login-Daten
    Public Class LoginData
        Public Property IP As String
        Public Property User As String
        Public Property Password As String
        Public Property Path As String
        Public Property SessionCreds As Boolean
        Public Property SessionUser As String
        Public Property SessionPassword As String
        Public Property ImportProfiles As Boolean

    End Class

    ' Speichert die gesamte Login-Datenliste sicher
    Public Sub SaveLoginData(logins As List(Of LoginData), filePath As String)
        Dim json As String = JsonConvert.SerializeObject(logins, Formatting.Indented)
        Dim clearBytes = Encoding.UTF8.GetBytes(json)
        Dim protectedBytes = ProtectedData.Protect(clearBytes, dpapiEntropy, DataProtectionScope.CurrentUser)
        Dim output(dpapiHeader.Length + protectedBytes.Length - 1) As Byte
        Buffer.BlockCopy(dpapiHeader, 0, output, 0, dpapiHeader.Length)
        Buffer.BlockCopy(protectedBytes, 0, output, dpapiHeader.Length, protectedBytes.Length)

        Dim temporaryFile = filePath & ".dpapi-migration"
        File.WriteAllBytes(temporaryFile, output)
        If File.Exists(filePath) Then
            File.Replace(temporaryFile, filePath, Nothing)
        Else
            File.Move(temporaryFile, filePath)
        End If
    End Sub

    ' Lädt die Login-Daten aus der verschlüsselten Datei
    Public Function LoadLoginData(filePath As String) As List(Of LoginData)
        If Not File.Exists(filePath) Then Return New List(Of LoginData)()
        Dim encrypted As Byte() = File.ReadAllBytes(filePath)
        Dim json As String
        Dim isDpapi = encrypted.Length > dpapiHeader.Length AndAlso
                      encrypted.Take(dpapiHeader.Length).SequenceEqual(dpapiHeader)

        If isDpapi Then
            Dim protectedBytes(encrypted.Length - dpapiHeader.Length - 1) As Byte
            Buffer.BlockCopy(encrypted, dpapiHeader.Length, protectedBytes, 0, protectedBytes.Length)
            Dim clearBytes = ProtectedData.Unprotect(protectedBytes, dpapiEntropy, DataProtectionScope.CurrentUser)
            json = Encoding.UTF8.GetString(clearBytes)
        Else
            json = DecryptStringFromBytes(encrypted, key, iv)
            If json Is Nothing Then json = DecryptStringFromBytes(encrypted, key_old, iv_old)
            If json Is Nothing Then Throw New CryptographicException("XIQ-SE credentials could not be decrypted.")
        End If

        Dim logins = JsonConvert.DeserializeObject(Of List(Of LoginData))(json)
        If Not isDpapi Then
            SaveLoginData(logins, filePath)
            Console.WriteLine("Migrated XIQ-SE credentials to Windows DPAPI.")
        End If
        Return logins
    End Function
    ' 🔹 Eintrag löschen nach IP
    Public Sub DeleteLoginData(ip As String, filePath As String)
        Dim loginList As List(Of LoginData) = LoadLoginData(filePath)
        Dim entryToRemove = loginList.FirstOrDefault(Function(l) l.IP = ip)

        If entryToRemove IsNot Nothing Then
            loginList.Remove(entryToRemove)
            SaveLoginData(loginList, filePath)
            Console.WriteLine($"Eintrag für IP {ip} wurde gelöscht.")
        Else
            Console.WriteLine($"Kein Eintrag für IP {ip} gefunden.")
        End If
    End Sub

    ' Fügt einen neuen Eintrag hinzu oder aktualisiert einen bestehenden
    Public Sub AddOrUpdateLoginData(filePath As String, newLogin As LoginData)
        Dim logins As List(Of LoginData) = LoadLoginData(filePath)

        Dim existingLogin As LoginData = logins.FirstOrDefault(Function(l) l.IP = newLogin.IP)

        If existingLogin IsNot Nothing Then
            ' Falls die IP bereits existiert, aktualisiere Benutzername und Passwort
            existingLogin.User = newLogin.User
            existingLogin.Password = newLogin.Password
            existingLogin.Path = newLogin.Path
            existingLogin.SessionCreds = newLogin.SessionCreds
            existingLogin.SessionUser = newLogin.SessionUser
            existingLogin.SessionPassword = newLogin.SessionPassword
            existingLogin.ImportProfiles = newLogin.ImportProfiles
            Console.WriteLine($"Login für {newLogin.IP} wurde aktualisiert.")
        Else
            ' Falls die IP nicht existiert, füge sie hinzu
            logins.Add(newLogin)
            Console.WriteLine($"Neuer Login für {newLogin.IP} wurde hinzugefügt.")
        End If

        SaveLoginData(logins, filePath)
    End Sub

    ' Holt Benutzername & Passwort zu einer IP
    Public Function GetLoginDataByIP(filePath As String, ip As String) As LoginData
        Dim logins As List(Of LoginData) = LoadLoginData(filePath)
        Return logins.FirstOrDefault(Function(l) l.IP = ip) ' Falls nicht gefunden, gibt es Nothing zurück
    End Function

    ' Verschlüsselt einen String mit AES
    Private Function EncryptStringToBytes(plainText As String, aesKey As Byte(), aesIV As Byte()) As Byte()
        Using aes As Aes = Aes.Create()
            aes.Key = aesKey
            aes.IV = aesIV
            Using encryptor As ICryptoTransform = aes.CreateEncryptor()
                Dim plainBytes As Byte() = Encoding.UTF8.GetBytes(plainText)
                Return encryptor.TransformFinalBlock(plainBytes, 0, plainBytes.Length)
            End Using
        End Using
    End Function

    ' Entschlüsselt einen Byte-Array mit AES
    Private Function DecryptStringFromBytes(encryptedBytes As Byte(), aesKey As Byte(), aesIV As Byte()) As String
        Using aes As Aes = Aes.Create()
            aes.Key = aesKey
            aes.IV = aesIV
            Try
                Using decryptor As ICryptoTransform = aes.CreateDecryptor()
                    Dim plainBytes As Byte() = decryptor.TransformFinalBlock(encryptedBytes, 0, encryptedBytes.Length)
                    Return Encoding.UTF8.GetString(plainBytes)
                End Using
            Catch ex As Exception
                Return Nothing
            End Try

        End Using
    End Function
End Module
