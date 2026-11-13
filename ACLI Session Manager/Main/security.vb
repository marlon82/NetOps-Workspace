Imports System.Security.Cryptography
Imports System.Text

Module PasswordSecurity

    ' Erzeuge einen sicheren Hash eines Passworts mit einem Salt.
    Public Function HashPassword(password As String) As String
        ' Erstelle einen kryptographisch sicheren Salt
        Dim saltBytes(15) As Byte
        Using rng As New RNGCryptoServiceProvider()
            rng.GetBytes(saltBytes)
        End Using

        ' Verwende PBKDF2 mit HMACSHA256
        Dim pbkdf2 As New Rfc2898DeriveBytes(password, saltBytes, 10000, HashAlgorithmName.SHA512)
        Dim hashBytes As Byte() = pbkdf2.GetBytes(32)

        ' Kombiniere Salt und Hash (Salt + Hash) und konvertiere zu Base64
        Dim saltAndHash As Byte() = saltBytes.Concat(hashBytes).ToArray()
        Return Convert.ToBase64String(saltAndHash)
    End Function

    ' Überprüfe ein Passwort gegen den gespeicherten Hash
    Public Function VerifyPassword(storedHash As String, password As String) As Boolean
        Dim saltAndHashBytes As Byte() = Convert.FromBase64String(storedHash)

        ' Extrahiere Salt (die ersten 16 Bytes)
        Dim saltBytes As Byte() = saltAndHashBytes.Take(16).ToArray()

        ' Berechne den Hash des eingegebenen Passworts mit dem extrahierten Salt
        Dim pbkdf2 As New Rfc2898DeriveBytes(password, saltBytes, 10000, HashAlgorithmName.SHA512)
        Dim hashBytes As Byte() = pbkdf2.GetBytes(32)

        ' Vergleiche den neuen Hash mit dem gespeicherten Hash (die letzten 32 Bytes)
        Dim storedHashBytes As Byte() = saltAndHashBytes.Skip(16).Take(32).ToArray()
        Return hashBytes.SequenceEqual(storedHashBytes)
    End Function

End Module