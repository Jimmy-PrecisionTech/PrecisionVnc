// PrecisionVnc - remote desktop viewer for Macs and VNC servers
// Copyright (c) 2026 Jimmy Björklund, Precision Tech (https://precisiontech.se/)
// SPDX-License-Identifier: MIT
// Licensed under the MIT License, see the LICENSE file. Provided "AS IS", without warranty of any kind; use at your own risk.

using System;
using System.Text;

namespace PrecisionVnc
{
    // Minimal DES (single block, ECB) used only for classic VNC authentication.
    // Implemented by hand because .NET's DES provider rejects "weak" keys,
    // which an empty or short VNC password can produce.
    static class Des
    {
        static readonly byte[] PC1 = {
            57,49,41,33,25,17,9,1,58,50,42,34,26,18,10,2,59,51,43,35,27,19,11,3,60,52,44,36,
            63,55,47,39,31,23,15,7,62,54,46,38,30,22,14,6,61,53,45,37,29,21,13,5,28,20,12,4 };
        static readonly byte[] PC2 = {
            14,17,11,24,1,5,3,28,15,6,21,10,23,19,12,4,26,8,16,7,27,20,13,2,
            41,52,31,37,47,55,30,40,51,45,33,48,44,49,39,56,34,53,46,42,50,36,29,32 };
        static readonly byte[] Shifts = { 1,1,2,2,2,2,2,2,1,2,2,2,2,2,2,1 };
        static readonly byte[] IP = {
            58,50,42,34,26,18,10,2,60,52,44,36,28,20,12,4,62,54,46,38,30,22,14,6,64,56,48,40,32,24,16,8,
            57,49,41,33,25,17,9,1,59,51,43,35,27,19,11,3,61,53,45,37,29,21,13,5,63,55,47,39,31,23,15,7 };
        static readonly byte[] FP = {
            40,8,48,16,56,24,64,32,39,7,47,15,55,23,63,31,38,6,46,14,54,22,62,30,37,5,45,13,53,21,61,29,
            36,4,44,12,52,20,60,28,35,3,43,11,51,19,59,27,34,2,42,10,50,18,58,26,33,1,41,9,49,17,57,25 };
        static readonly byte[] E = {
            32,1,2,3,4,5,4,5,6,7,8,9,8,9,10,11,12,13,12,13,14,15,16,17,
            16,17,18,19,20,21,20,21,22,23,24,25,24,25,26,27,28,29,28,29,30,31,32,1 };
        static readonly byte[] P = {
            16,7,20,21,29,12,28,17,1,15,23,26,5,18,31,10,2,8,24,14,32,27,3,9,19,13,30,6,22,11,4,25 };
        static readonly byte[][] S = {
            new byte[] {14,4,13,1,2,15,11,8,3,10,6,12,5,9,0,7, 0,15,7,4,14,2,13,1,10,6,12,11,9,5,3,8,
                        4,1,14,8,13,6,2,11,15,12,9,7,3,10,5,0, 15,12,8,2,4,9,1,7,5,11,3,14,10,0,6,13},
            new byte[] {15,1,8,14,6,11,3,4,9,7,2,13,12,0,5,10, 3,13,4,7,15,2,8,14,12,0,1,10,6,9,11,5,
                        0,14,7,11,10,4,13,1,5,8,12,6,9,3,2,15, 13,8,10,1,3,15,4,2,11,6,7,12,0,5,14,9},
            new byte[] {10,0,9,14,6,3,15,5,1,13,12,7,11,4,2,8, 13,7,0,9,3,4,6,10,2,8,5,14,12,11,15,1,
                        13,6,4,9,8,15,3,0,11,1,2,12,5,10,14,7, 1,10,13,0,6,9,8,7,4,15,14,3,11,5,2,12},
            new byte[] {7,13,14,3,0,6,9,10,1,2,8,5,11,12,4,15, 13,8,11,5,6,15,0,3,4,7,2,12,1,10,14,9,
                        10,6,9,0,12,11,7,13,15,1,3,14,5,2,8,4, 3,15,0,6,10,1,13,8,9,4,5,11,12,7,2,14},
            new byte[] {2,12,4,1,7,10,11,6,8,5,3,15,13,0,14,9, 14,11,2,12,4,7,13,1,5,0,15,10,3,9,8,6,
                        4,2,1,11,10,13,7,8,15,9,12,5,6,3,0,14, 11,8,12,7,1,14,2,13,6,15,0,9,10,4,5,3},
            new byte[] {12,1,10,15,9,2,6,8,0,13,3,4,14,7,5,11, 10,15,4,2,7,12,9,5,6,1,13,14,0,11,3,8,
                        9,14,15,5,2,8,12,3,7,0,4,10,1,13,11,6, 4,3,2,12,9,5,15,10,11,14,1,7,6,0,8,13},
            new byte[] {4,11,2,14,15,0,8,13,3,12,9,7,5,10,6,1, 13,0,11,7,4,9,1,10,14,3,5,12,2,15,8,6,
                        1,4,11,13,12,3,7,14,10,15,6,8,0,5,9,2, 6,11,13,8,1,4,10,7,9,5,0,15,14,2,3,12},
            new byte[] {13,2,8,4,6,15,11,1,10,9,3,14,5,0,12,7, 1,15,13,8,10,3,7,4,12,5,6,11,0,14,9,2,
                        7,11,4,1,9,12,14,2,0,6,10,13,15,3,5,8, 2,1,14,7,4,10,8,13,15,12,9,0,3,5,6,11}
        };

        public static byte[] EncryptBlock(byte[] key8, byte[] block8)
        {
            bool[] k = Permute(ToBits(key8), PC1);
            bool[] c = new bool[28], d = new bool[28], cd = new bool[56];
            Array.Copy(k, 0, c, 0, 28);
            Array.Copy(k, 28, d, 0, 28);
            bool[][] sub = new bool[16][];
            for (int r = 0; r < 16; r++)
            {
                c = Rotl(c, Shifts[r]);
                d = Rotl(d, Shifts[r]);
                Array.Copy(c, 0, cd, 0, 28);
                Array.Copy(d, 0, cd, 28, 28);
                sub[r] = Permute(cd, PC2);
            }

            bool[] m = Permute(ToBits(block8), IP);
            bool[] l = new bool[32], rr = new bool[32];
            Array.Copy(m, 0, l, 0, 32);
            Array.Copy(m, 32, rr, 0, 32);
            for (int r = 0; r < 16; r++)
            {
                bool[] f = F(rr, sub[r]);
                bool[] nr = new bool[32];
                for (int i = 0; i < 32; i++) nr[i] = l[i] ^ f[i];
                l = rr;
                rr = nr;
            }
            bool[] pre = new bool[64];
            Array.Copy(rr, 0, pre, 0, 32);
            Array.Copy(l, 0, pre, 32, 32);
            return FromBits(Permute(pre, FP));
        }

        static bool[] F(bool[] r, bool[] k)
        {
            bool[] e = Permute(r, E);
            bool[] o = new bool[32];
            for (int s = 0; s < 8; s++)
            {
                int b = s * 6;
                int[] v = new int[6];
                for (int j = 0; j < 6; j++) v[j] = (e[b + j] ^ k[b + j]) ? 1 : 0;
                int row = v[0] * 2 + v[5];
                int col = v[1] * 8 + v[2] * 4 + v[3] * 2 + v[4];
                int val = S[s][row * 16 + col];
                for (int j = 0; j < 4; j++) o[s * 4 + j] = ((val >> (3 - j)) & 1) != 0;
            }
            return Permute(o, P);
        }

        static bool[] Rotl(bool[] a, int n)
        {
            bool[] r = new bool[a.Length];
            for (int i = 0; i < a.Length; i++) r[i] = a[(i + n) % a.Length];
            return r;
        }

        static bool[] Permute(bool[] input, byte[] table)
        {
            bool[] r = new bool[table.Length];
            for (int i = 0; i < table.Length; i++) r[i] = input[table[i] - 1];
            return r;
        }

        static bool[] ToBits(byte[] b)
        {
            bool[] r = new bool[b.Length * 8];
            for (int i = 0; i < r.Length; i++) r[i] = ((b[i / 8] >> (7 - i % 8)) & 1) != 0;
            return r;
        }

        static byte[] FromBits(bool[] bits)
        {
            byte[] r = new byte[bits.Length / 8];
            for (int i = 0; i < bits.Length; i++)
                if (bits[i]) r[i / 8] |= (byte)(0x80 >> (i % 8));
            return r;
        }

        static byte ReverseBits(byte b)
        {
            int r = 0;
            for (int i = 0; i < 8; i++)
                if ((b & (1 << i)) != 0) r |= 1 << (7 - i);
            return (byte)r;
        }

        // VNC auth: DES-encrypt the 16-byte challenge with the password
        // (max 8 chars, zero padded, each byte bit-reversed) as key.
        public static byte[] VncAuthResponse(string password, byte[] challenge)
        {
            byte[] pw = Encoding.GetEncoding(28591).GetBytes(password ?? "");
            byte[] key = new byte[8];
            for (int i = 0; i < 8 && i < pw.Length; i++) key[i] = ReverseBits(pw[i]);
            byte[] result = new byte[16];
            for (int blk = 0; blk < 2; blk++)
            {
                byte[] block = new byte[8];
                Array.Copy(challenge, blk * 8, block, 0, 8);
                Array.Copy(EncryptBlock(key, block), 0, result, blk * 8, 8);
            }
            return result;
        }
    }
}
